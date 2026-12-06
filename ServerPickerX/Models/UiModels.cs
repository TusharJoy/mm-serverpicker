using System;

namespace ServerPickerX.Models
{
    public enum ToastSeverity
    {
        Info,
        Success,
        Warning,
        Error
    }

    public sealed record ToastNotificationItem
    {
        public Guid Id { get; init; } = Guid.NewGuid();
        public string Title { get; init; } = string.Empty;
        public string Message { get; init; } = string.Empty;
        public ToastSeverity Severity { get; init; } = ToastSeverity.Info;
    }

    public sealed record ActivityLogEntry
    {
        public DateTime TimestampLocal { get; init; } = DateTime.Now;
        public string Category { get; init; } = string.Empty;
        public string Message { get; init; } = string.Empty;
        public ToastSeverity Severity { get; init; } = ToastSeverity.Info;

        public string TimeDisplay => TimestampLocal.ToString("HH:mm:ss");
    }
}
