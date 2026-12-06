using ServerPickerX.Services.SystemFirewalls;
using Xunit;

namespace ServerPickerX.Tests.Services.SystemFirewalls
{
    public class MacPrivilegedHelperTests
    {
        private const string Prefix = "/sbin/pfctl -a 'com.apple/serverpicker.plus' ";

        [Fact]
        public void TryMapScript_RecognisesShowFlushAndLoad()
        {
            Assert.True(MacPrivilegedHelper.TryMapScript(Prefix + "-sr", out string cmd, out string? arg));
            Assert.Equal("show", cmd);
            Assert.Null(arg);

            Assert.True(MacPrivilegedHelper.TryMapScript(Prefix + "-F rules", out cmd, out arg));
            Assert.Equal("flush", cmd);

            Assert.True(MacPrivilegedHelper.TryMapScript(Prefix + "-f '/tmp/spplus-abc/spplus_1.pf' && (/sbin/pfctl -e 2>/dev/null || true)", out cmd, out arg));
            Assert.Equal("load", cmd);
            Assert.Equal("/tmp/spplus-abc/spplus_1.pf", arg);
        }

        [Theory]
        [InlineData("rm -rf /")]
        [InlineData("/sbin/pfctl -a 'other' -sr")]
        [InlineData("/sbin/pfctl -a 'com.apple/serverpicker.plus' -sr; id")]
        public void TryMapScript_RejectsAnythingElse(string script)
        {
            Assert.False(MacPrivilegedHelper.TryMapScript(script, out _, out _));
        }

        [Fact]
        public void RootLoopScript_HasNoSingleQuotesSoItCanBeWrappedInBashC()
        {
            Assert.DoesNotContain('\'', MacPrivilegedHelper.RootLoopScript);
        }
    }
}
