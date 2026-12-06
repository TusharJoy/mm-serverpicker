using Avalonia.Data.Converters;
using Avalonia.Media;
using ServerPickerX.Models;
using ServerPickerX.Services.Network;
using System;
using System.Globalization;

namespace ServerPickerX.Converters
{
    public sealed class FirewallStateBrushConverter : IValueConverter
    {
        private static readonly IBrush BlockedBrush = new SolidColorBrush(Color.Parse("#F04455"));
        private static readonly IBrush UnblockedBrush = new SolidColorBrush(Color.Parse("#4ADE80"));
        private static readonly IBrush PartialBrush = new SolidColorBrush(Color.Parse("#FBBF24"));
        private static readonly IBrush MutedBrush = new SolidColorBrush(Color.Parse("#808080"));

        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value is ServerFirewallState state
                ? state switch
                {
                    ServerFirewallState.Blocked => BlockedBrush,
                    ServerFirewallState.Unblocked => UnblockedBrush,
                    ServerFirewallState.Partial => PartialBrush,
                    ServerFirewallState.OperationInProgress => PartialBrush,
                    _ => MutedBrush
                }
                : MutedBrush;
        }

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }

    public sealed class FirewallStateTintBrushConverter : IValueConverter
    {
        private static readonly IBrush BlockedTint = new SolidColorBrush(Color.Parse("#1DF04455"));
        private static readonly IBrush UnblockedTint = new SolidColorBrush(Color.Parse("#1A4ADE80"));
        private static readonly IBrush PartialTint = new SolidColorBrush(Color.Parse("#1AFBBF24"));
        private static readonly IBrush MutedTint = new SolidColorBrush(Color.Parse("#1A808080"));

        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value is ServerFirewallState state
                ? state switch
                {
                    ServerFirewallState.Blocked => BlockedTint,
                    ServerFirewallState.Unblocked => UnblockedTint,
                    ServerFirewallState.Partial => PartialTint,
                    ServerFirewallState.OperationInProgress => PartialTint,
                    _ => MutedTint
                }
                : MutedTint;
        }

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }

    public sealed class DiagnosticSeverityBrushConverter : IValueConverter
    {
        private static readonly IBrush HealthyBrush = new SolidColorBrush(Color.Parse("#4ADE80"));
        private static readonly IBrush WarningBrush = new SolidColorBrush(Color.Parse("#FBBF24"));
        private static readonly IBrush ErrorBrush = new SolidColorBrush(Color.Parse("#F04455"));
        private static readonly IBrush InfoBrush = new SolidColorBrush(Color.Parse("#A3A3A3"));

        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value is DiagnosticSeverity sev
                ? sev switch
                {
                    DiagnosticSeverity.Healthy => HealthyBrush,
                    DiagnosticSeverity.Warning => WarningBrush,
                    DiagnosticSeverity.Error => ErrorBrush,
                    _ => InfoBrush
                }
                : InfoBrush;
        }

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }

    public sealed class CleanupStatusBrushConverter : IValueConverter
    {
        private static readonly IBrush RemovedBrush = new SolidColorBrush(Color.Parse("#4ADE80"));
        private static readonly IBrush FailedBrush = new SolidColorBrush(Color.Parse("#F04455"));
        private static readonly IBrush WarnBrush = new SolidColorBrush(Color.Parse("#FBBF24"));
        private static readonly IBrush MutedBrush = new SolidColorBrush(Color.Parse("#808080"));

        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value is CleanupCategoryStatus st
                ? st switch
                {
                    CleanupCategoryStatus.Removed => RemovedBrush,
                    CleanupCategoryStatus.Failed => FailedBrush,
                    CleanupCategoryStatus.RestartRequired => WarnBrush,
                    _ => MutedBrush
                }
                : MutedBrush;
        }

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }

    public sealed class ToastSeverityBrushConverter : IValueConverter
    {
        private static readonly IBrush SuccessBrush = new SolidColorBrush(Color.Parse("#4ADE80"));
        private static readonly IBrush WarningBrush = new SolidColorBrush(Color.Parse("#FBBF24"));
        private static readonly IBrush ErrorBrush = new SolidColorBrush(Color.Parse("#F04455"));
        private static readonly IBrush InfoBrush = new SolidColorBrush(Color.Parse("#E5E5E5"));

        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value is ToastSeverity sev
                ? sev switch
                {
                    ToastSeverity.Success => SuccessBrush,
                    ToastSeverity.Warning => WarningBrush,
                    ToastSeverity.Error => ErrorBrush,
                    _ => InfoBrush
                }
                : InfoBrush;
        }

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }
}
