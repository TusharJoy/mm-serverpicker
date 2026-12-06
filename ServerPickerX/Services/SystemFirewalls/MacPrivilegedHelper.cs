using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ServerPickerX.Services.SystemFirewalls
{
    /// <summary>
    /// Gives the macOS firewall backend ONE administrator prompt per app session.
    ///
    /// The first privileged pf change shows the normal macOS password / Touch ID dialog (via osascript) and starts a
    /// tiny root shell loop in the background. The loop only understands three requests: show, flush and load
    /// (all hard-wired to the ServerPicker+ pf anchor). Later changes are sent to it through a user-owned FIFO, so no
    /// further prompts appear. The loop exits when the app exits (or its parent process disappears).
    ///
    /// Safety notes:
    ///  - The root script is passed inline on the osascript command line, never read from a user-writable file.
    ///  - A request can only name a rules file inside the helper's private 0700 directory; the helper refuses
    ///    symlinks and ".." and can only load that file into the ServerPicker+ anchor.
    ///  - Any process running as the same user could write to the FIFO, but that is limited to adding or removing
    ///    pf block rules inside the anchor, which the user can already do through the app.
    /// </summary>
    internal static class MacPrivilegedHelper
    {
        private const string Anchor = "com.apple/serverpicker.plus";
        private const string PfctlPath = "/sbin/pfctl";

        // Deliberately free of single quotes so it can be wrapped in '...' for bash -c.
        internal const string RootLoopScript = @"
REQ=""$1""; D=""$2""; P=""$3""; PF=/sbin/pfctl; A=com.apple/serverpicker.plus
exec 3<>""$REQ""
echo $$ > ""$D/pid""
while kill -0 ""$P"" 2>/dev/null; do
  if read -r -t 2 -u 3 id cmd arg; then
    case ""$id"" in """") continue;; *[!0-9a-f]*) continue;; esac
    rc=64
    : > ""$D/out.$id""; : > ""$D/err.$id""
    case ""$cmd"" in
      show) $PF -a ""$A"" -sr > ""$D/out.$id"" 2> ""$D/err.$id""; rc=$?;;
      flush) $PF -a ""$A"" -F rules > ""$D/out.$id"" 2> ""$D/err.$id""; rc=$?;;
      load)
        case ""$arg"" in
          *..*) echo bad-path > ""$D/err.$id"";;
          ""$D""/*.pf)
            if [ -f ""$arg"" ] && [ ! -L ""$arg"" ]; then
              $PF -a ""$A"" -f ""$arg"" > ""$D/out.$id"" 2> ""$D/err.$id""; rc=$?
              if [ $rc -eq 0 ]; then $PF -e > /dev/null 2>&1; fi
            else echo bad-file > ""$D/err.$id""; fi;;
          *) echo bad-path > ""$D/err.$id"";;
        esac;;
      quit) exit 0;;
      *) echo unsupported > ""$D/err.$id"";;
    esac
    echo $rc > ""$D/rc.$id""
    : > ""$D/done.$id""
  fi
done
";

        private static readonly SemaphoreSlim Gate = new(1, 1);
        private static string? _dir;
        private static string? _fifo;
        private static bool _exitHooked;

        /// <summary>True when the helper has been started this session and its FIFO still exists.</summary>
        internal static bool IsRunning => _fifo != null && _dir != null && File.Exists(_fifo) && IsAlive();

        // Writing to a FIFO with no reader blocks forever, so confirm the root loop is still there first.
        private static bool IsAlive()
        {
            try
            {
                string pidFile = Path.Combine(_dir!, "pid");
                if (!File.Exists(pidFile) || !int.TryParse(File.ReadAllText(pidFile).Trim(), out int pid))
                {
                    return false;
                }

                using Process p = Process.GetProcessById(pid);
                return !p.HasExited;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Maps the backend's known pf shell snippets to helper requests. Returns false for anything else.</summary>
        internal static bool TryMapScript(string script, out string command, out string? argument)
        {
            command = string.Empty;
            argument = null;
            string prefix = $"{PfctlPath} -a '{Anchor}' ";

            if (script == prefix + "-sr")
            {
                command = "show";
                return true;
            }

            if (script == prefix + "-F rules")
            {
                command = "flush";
                return true;
            }

            if (script.StartsWith(prefix + "-f '", StringComparison.Ordinal))
            {
                int start = prefix.Length + 4;
                int end = script.IndexOf('\'', start);
                if (end > start)
                {
                    command = "load";
                    argument = script.Substring(start, end - start);
                    return true;
                }
            }

            return false;
        }

        /// <summary>Directory where rules files must be written so the helper accepts them.</summary>
        internal static string? RulesDirectory => _dir;

        /// <summary>
        /// Runs a request through the helper, starting it (one admin prompt) if needed and allowed.
        /// Returns null when the helper is not running and prompting is not allowed, or could not be started.
        /// </summary>
        internal static async Task<(int ExitCode, string StdOut, string StdErr)?> RunAsync(
            string command,
            string? argument,
            bool allowPrompt,
            Func<string, string[], CancellationToken, Task<(int ExitCode, string StdOut, string StdErr)>> runProcess,
            CancellationToken ct)
        {
            await Gate.WaitAsync(ct);
            try
            {
                if (!IsRunning)
                {
                    if (!allowPrompt)
                    {
                        return null;
                    }

                    (int exit, string error)? startFailure = await StartAsync(runProcess, ct);
                    if (startFailure != null)
                    {
                        return (startFailure.Value.exit, string.Empty, startFailure.Value.error);
                    }
                }

                string id = Guid.NewGuid().ToString("N")[..16];
                string line = argument == null ? $"{id} {command}" : $"{id} {command} {argument}";
                try
                {
                    await using (var fifo = new FileStream(_fifo!, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
                    {
                        byte[] bytes = Encoding.UTF8.GetBytes(line + "\n");
                        await fifo.WriteAsync(bytes, ct);
                        await fifo.FlushAsync(ct);
                    }

                    string done = Path.Combine(_dir!, $"done.{id}");
                    DateTime deadline = DateTime.UtcNow.AddSeconds(30);
                    while (!File.Exists(done))
                    {
                        if (DateTime.UtcNow > deadline)
                        {
                            Reset();
                            return (1, string.Empty, "The ServerPicker+ firewall helper did not respond.");
                        }

                        await Task.Delay(15, ct);
                    }

                    int rc = int.TryParse((await File.ReadAllTextAsync(Path.Combine(_dir!, $"rc.{id}"), ct)).Trim(), out int parsed) ? parsed : 1;
                    string stdOut = (await File.ReadAllTextAsync(Path.Combine(_dir!, $"out.{id}"), ct)).Trim();
                    string stdErr = (await File.ReadAllTextAsync(Path.Combine(_dir!, $"err.{id}"), ct)).Trim();
                    foreach (string prefix in new[] { "done", "rc", "out", "err" })
                    {
                        try { File.Delete(Path.Combine(_dir!, $"{prefix}.{id}")); } catch { }
                    }

                    return (rc, stdOut, stdErr);
                }
                catch (IOException ex)
                {
                    Reset();
                    return (1, string.Empty, ex.Message);
                }
            }
            finally
            {
                Gate.Release();
            }
        }

        private static async Task<(int, string)?> StartAsync(
            Func<string, string[], CancellationToken, Task<(int ExitCode, string StdOut, string StdErr)>> runProcess,
            CancellationToken ct)
        {
            try
            {
                string dir = Path.Combine(Path.GetTempPath(), "spplus-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                string fifo = Path.Combine(dir, "req");

                (int mk, _, string mkErr) = await runProcess("/usr/bin/mkfifo", ["-m", "600", fifo], ct);
                if (mk != 0)
                {
                    TryDeleteDir(dir);
                    return (mk, "Could not create helper pipe: " + mkErr);
                }

                string parentPid = Environment.ProcessId.ToString();
                string shell = $"/bin/bash -c '{RootLoopScript}' bash {Q(fifo)} {Q(dir)} {parentPid} > /dev/null 2>&1 &";
                string appleScript = "do shell script \"" + shell.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", string.Empty).Replace("\n", "\\n") +
                                     "\" with prompt \"ServerPicker+ needs permission to change firewall rules. You will only be asked once while the app is open.\" with administrator privileges";

                (int exit, _, string err) = await runProcess("/usr/bin/osascript", ["-e", appleScript], ct);
                if (exit != 0)
                {
                    TryDeleteDir(dir);
                    return (exit, err);
                }

                DateTime pidDeadline = DateTime.UtcNow.AddSeconds(5);
                while (!File.Exists(Path.Combine(dir, "pid")) && DateTime.UtcNow < pidDeadline)
                {
                    await Task.Delay(50, ct);
                }

                _dir = dir;
                _fifo = fifo;
                if (!IsAlive())
                {
                    Reset();
                    TryDeleteDir(dir);
                    return (1, "The firewall helper did not start.");
                }

                if (!_exitHooked)
                {
                    _exitHooked = true;
                    AppDomain.CurrentDomain.ProcessExit += (_, _) => Shutdown();
                }

                return null;
            }
            catch (Exception ex)
            {
                return (1, ex.Message);
            }
        }

        private static string Q(string value) => "'" + value.Replace("'", "'\\''") + "'";

        /// <summary>Asks the helper to quit and removes its directory. Safe to call repeatedly.</summary>
        internal static void Shutdown()
        {
            string? fifo = _fifo;
            string? dir = _dir;
            if (fifo == null || dir == null)
            {
                return;
            }

            try
            {
                using var stream = new FileStream(fifo, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
                byte[] bytes = Encoding.UTF8.GetBytes("0 quit\n");
                stream.Write(bytes, 0, bytes.Length);
            }
            catch
            {
            }

            Reset();
            TryDeleteDir(dir);
        }

        private static void Reset()
        {
            _fifo = null;
            _dir = null;
        }

        private static void TryDeleteDir(string dir)
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }
}
