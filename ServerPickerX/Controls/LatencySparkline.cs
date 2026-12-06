using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ServerPickerX.Controls
{
    /// <summary>
    /// Lightweight, zero-dependency latency history sparkline control.
    /// Renders recent RTT samples as a subtle monochromatic polyline.
    /// </summary>
    public sealed class LatencySparkline : Control
    {
        public static readonly StyledProperty<IReadOnlyList<long>?> SamplesProperty =
            AvaloniaProperty.Register<LatencySparkline, IReadOnlyList<long>?>(nameof(Samples));

        public static readonly StyledProperty<IBrush?> StrokeBrushProperty =
            AvaloniaProperty.Register<LatencySparkline, IBrush?>(nameof(StrokeBrush), new SolidColorBrush(Color.Parse("#A3A3A3")));

        public IReadOnlyList<long>? Samples
        {
            get => GetValue(SamplesProperty);
            set => SetValue(SamplesProperty, value);
        }

        public IBrush? StrokeBrush
        {
            get => GetValue(StrokeBrushProperty);
            set => SetValue(StrokeBrushProperty, value);
        }

        static LatencySparkline()
        {
            AffectsRender<LatencySparkline>(SamplesProperty, StrokeBrushProperty);
        }

        public override void Render(DrawingContext context)
        {
            IReadOnlyList<long>? samples = Samples;
            if (samples == null || samples.Count < 2)
            {
                return;
            }

            double w = Bounds.Width;
            double h = Bounds.Height;
            if (w <= 4 || h <= 4)
            {
                return;
            }

            long min = samples.Min();
            long max = samples.Max();
            long span = Math.Max(10, max - min);

            var geometry = new StreamGeometry();
            using (StreamGeometryContext ctx = geometry.Open())
            {
                for (int i = 0; i < samples.Count; i++)
                {
                    double x = (i / (double)(samples.Count - 1)) * (w - 2) + 1;
                    double norm = (samples[i] - min) / (double)span;
                    double y = (h - 2) - (norm * (h - 4)) - 1;

                    if (i == 0)
                    {
                        ctx.BeginFigure(new Point(x, y), false);
                    }
                    else
                    {
                        ctx.LineTo(new Point(x, y));
                    }
                }
            }

            var pen = new Pen(StrokeBrush ?? Brushes.Silver, 1.35, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            context.DrawGeometry(null, pen, geometry);
        }
    }
}
