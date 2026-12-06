using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using System;

namespace ServerPickerX.Controls
{
    /// <summary>
    /// Reusable OLED surface container with concentrated cursor-responsive perimeter lighting,
    /// persistent selection glow, and brief tactile press feedback.
    /// Zero continuous background timers; fade animations run only during enter/leave transitions.
    /// </summary>
    public class SpotlightBorder : Decorator
    {
        public static readonly StyledProperty<CornerRadius> CornerRadiusProperty =
            AvaloniaProperty.Register<SpotlightBorder, CornerRadius>(nameof(CornerRadius), new CornerRadius(8));

        public static readonly StyledProperty<double> BorderThicknessValueProperty =
            AvaloniaProperty.Register<SpotlightBorder, double>(nameof(BorderThicknessValue), 1.0);

        public static readonly StyledProperty<IBrush?> SurfaceBrushProperty =
            AvaloniaProperty.Register<SpotlightBorder, IBrush?>(nameof(SurfaceBrush), new SolidColorBrush(Color.Parse("#101010")));

        public static readonly StyledProperty<IBrush?> HoverSurfaceBrushProperty =
            AvaloniaProperty.Register<SpotlightBorder, IBrush?>(nameof(HoverSurfaceBrush), new SolidColorBrush(Color.Parse("#161616")));

        public static readonly StyledProperty<IBrush?> SelectedSurfaceBrushProperty =
            AvaloniaProperty.Register<SpotlightBorder, IBrush?>(nameof(SelectedSurfaceBrush), new SolidColorBrush(Color.Parse("#1E1E1E")));

        public static readonly StyledProperty<IBrush?> NormalBorderBrushProperty =
            AvaloniaProperty.Register<SpotlightBorder, IBrush?>(nameof(NormalBorderBrush), new SolidColorBrush(Color.Parse("#262626")));

        public static readonly StyledProperty<IBrush?> SelectedBorderBrushProperty =
            AvaloniaProperty.Register<SpotlightBorder, IBrush?>(nameof(SelectedBorderBrush), new SolidColorBrush(Color.Parse("#E5E5E5")));

        public static readonly StyledProperty<Color> SpotlightColorProperty =
            AvaloniaProperty.Register<SpotlightBorder, Color>(nameof(SpotlightColor), Colors.White);

        public static readonly StyledProperty<bool> IsSelectedProperty =
            AvaloniaProperty.Register<SpotlightBorder, bool>(nameof(IsSelected), false);

        public static readonly StyledProperty<bool> IsGlowEnabledProperty =
            AvaloniaProperty.Register<SpotlightBorder, bool>(nameof(IsGlowEnabled), true);

        public static readonly StyledProperty<double> GlowIntensityProperty =
            AvaloniaProperty.Register<SpotlightBorder, double>(nameof(GlowIntensity), 0.75);

        public static readonly StyledProperty<bool> AnimationsEnabledProperty =
            AvaloniaProperty.Register<SpotlightBorder, bool>(nameof(AnimationsEnabled), true);

        public static readonly StyledProperty<bool> ReducedMotionProperty =
            AvaloniaProperty.Register<SpotlightBorder, bool>(nameof(ReducedMotion), false);

        public static readonly StyledProperty<double> SpotlightRadiusProperty =
            AvaloniaProperty.Register<SpotlightBorder, double>(nameof(SpotlightRadius), 115.0);

        public CornerRadius CornerRadius
        {
            get => GetValue(CornerRadiusProperty);
            set => SetValue(CornerRadiusProperty, value);
        }

        public double BorderThicknessValue
        {
            get => GetValue(BorderThicknessValueProperty);
            set => SetValue(BorderThicknessValueProperty, value);
        }

        public IBrush? SurfaceBrush
        {
            get => GetValue(SurfaceBrushProperty);
            set => SetValue(SurfaceBrushProperty, value);
        }

        public IBrush? HoverSurfaceBrush
        {
            get => GetValue(HoverSurfaceBrushProperty);
            set => SetValue(HoverSurfaceBrushProperty, value);
        }

        public IBrush? SelectedSurfaceBrush
        {
            get => GetValue(SelectedSurfaceBrushProperty);
            set => SetValue(SelectedSurfaceBrushProperty, value);
        }

        public IBrush? NormalBorderBrush
        {
            get => GetValue(NormalBorderBrushProperty);
            set => SetValue(NormalBorderBrushProperty, value);
        }

        public IBrush? SelectedBorderBrush
        {
            get => GetValue(SelectedBorderBrushProperty);
            set => SetValue(SelectedBorderBrushProperty, value);
        }

        public Color SpotlightColor
        {
            get => GetValue(SpotlightColorProperty);
            set => SetValue(SpotlightColorProperty, value);
        }

        public bool IsSelected
        {
            get => GetValue(IsSelectedProperty);
            set => SetValue(IsSelectedProperty, value);
        }

        public bool IsGlowEnabled
        {
            get => GetValue(IsGlowEnabledProperty);
            set => SetValue(IsGlowEnabledProperty, value);
        }

        public double GlowIntensity
        {
            get => GetValue(GlowIntensityProperty);
            set => SetValue(GlowIntensityProperty, value);
        }

        public bool AnimationsEnabled
        {
            get => GetValue(AnimationsEnabledProperty);
            set => SetValue(AnimationsEnabledProperty, value);
        }

        public bool ReducedMotion
        {
            get => GetValue(ReducedMotionProperty);
            set => SetValue(ReducedMotionProperty, value);
        }

        public double SpotlightRadius
        {
            get => GetValue(SpotlightRadiusProperty);
            set => SetValue(SpotlightRadiusProperty, value);
        }

        private Point _pointerPosition;
        private bool _isHovered;
        private bool _isPressed;
        private double _hoverAlpha;
        private double _targetHoverAlpha;
        private DispatcherTimer? _fadeTimer;

        static SpotlightBorder()
        {
            AffectsRender<SpotlightBorder>(
                CornerRadiusProperty,
                BorderThicknessValueProperty,
                SurfaceBrushProperty,
                HoverSurfaceBrushProperty,
                SelectedSurfaceBrushProperty,
                NormalBorderBrushProperty,
                SelectedBorderBrushProperty,
                SpotlightColorProperty,
                IsSelectedProperty,
                IsGlowEnabledProperty,
                GlowIntensityProperty,
                SpotlightRadiusProperty);
        }

        public void SetSimulatedHoverState(bool isHovered, Point? pointerPosition = null)
        {
            _isHovered = isHovered;
            if (pointerPosition.HasValue)
            {
                _pointerPosition = pointerPosition.Value;
            }

            _hoverAlpha = isHovered ? 1.0 : 0.0;
            _targetHoverAlpha = _hoverAlpha;
            StopFadeTimer();
            InvalidateVisual();
        }

        protected override void OnPointerEntered(PointerEventArgs e)
        {
            base.OnPointerEntered(e);
            _isHovered = true;
            _pointerPosition = e.GetPosition(this);
            StartFadeTo(1.0);
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            _pointerPosition = e.GetPosition(this);
            if (_isHovered && IsGlowEnabled)
            {
                InvalidateVisual();
            }
        }

        protected override void OnPointerExited(PointerEventArgs e)
        {
            base.OnPointerExited(e);
            _isHovered = false;
            _isPressed = false;
            UpdatePressTransform();
            StartFadeTo(0.0);
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            _isPressed = true;
            _pointerPosition = e.GetPosition(this);
            UpdatePressTransform();
            InvalidateVisual();
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (_isPressed)
            {
                _isPressed = false;
                UpdatePressTransform();
                InvalidateVisual();
            }
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            _isHovered = false;
            _isPressed = false;
            _hoverAlpha = 0.0;
            _targetHoverAlpha = 0.0;
            RenderTransform = null;
            StopFadeTimer();
        }

        private void UpdatePressTransform()
        {
            if (!_isPressed || !AnimationsEnabled || ReducedMotion)
            {
                RenderTransform = null;
                return;
            }

            RenderTransformOrigin = RelativePoint.Center;
            RenderTransform = new ScaleTransform(0.988, 0.988);
        }

        private void StartFadeTo(double target)
        {
            _targetHoverAlpha = target;
            if (!AnimationsEnabled || ReducedMotion)
            {
                _hoverAlpha = target;
                StopFadeTimer();
                InvalidateVisual();
                return;
            }

            if (_fadeTimer == null)
            {
                _fadeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
                _fadeTimer.Tick += OnFadeTimerTick;
            }

            if (!_fadeTimer.IsEnabled)
            {
                _fadeTimer.Start();
            }
        }

        private void OnFadeTimerTick(object? sender, EventArgs e)
        {
            const double step = 0.14;
            if (Math.Abs(_targetHoverAlpha - _hoverAlpha) <= step)
            {
                _hoverAlpha = _targetHoverAlpha;
                StopFadeTimer();
            }
            else
            {
                _hoverAlpha += _targetHoverAlpha > _hoverAlpha ? step : -step;
            }

            InvalidateVisual();
        }

        private void StopFadeTimer()
        {
            if (_fadeTimer == null)
            {
                return;
            }

            _fadeTimer.Stop();
            _fadeTimer.Tick -= OnFadeTimerTick;
            _fadeTimer = null;
        }

        public override void Render(DrawingContext context)
        {
            Rect bounds = new(Bounds.Size);
            if (bounds.Width <= 0 || bounds.Height <= 0)
            {
                return;
            }

            double corner = Math.Max(0, CornerRadius.TopLeft);
            double thickness = Math.Max(0.5, BorderThicknessValue);
            Rect insetRect = bounds.Deflate(thickness * 0.5);

            // 1. Background surface (keep subtle so hover lighting stays focused on perimeter)
            IBrush? bgBrush = IsSelected
                ? SelectedSurfaceBrush
                : (_isHovered ? HoverSurfaceBrush : SurfaceBrush);

            if (bgBrush != null)
            {
                context.DrawRectangle(bgBrush, null, insetRect, corner, corner);
            }

            double clampedIntensity = Math.Clamp(GlowIntensity, 0.0, 1.0);
            Color spotColor = SpotlightColor;

            // 2. Restrained localized radial surface sheen right under cursor
            if (IsGlowEnabled && _hoverAlpha > 0.01 && clampedIntensity > 0.01)
            {
                byte surfaceAlpha = (byte)Math.Clamp(Math.Round(15 * clampedIntensity * _hoverAlpha), 0, 255);
                if (surfaceAlpha > 0)
                {
                    var relativeCenter = new RelativePoint(
                        Math.Clamp(_pointerPosition.X / bounds.Width, 0, 1),
                        Math.Clamp(_pointerPosition.Y / bounds.Height, 0, 1),
                        RelativeUnit.Relative);

                    double sheenRadius = Math.Max(60, SpotlightRadius * 0.9);
                    var surfaceRadial = new RadialGradientBrush
                    {
                        Center = relativeCenter,
                        GradientOrigin = relativeCenter,
                        RadiusX = new RelativeScalar(sheenRadius / Math.Max(1, bounds.Width), RelativeUnit.Relative),
                        RadiusY = new RelativeScalar(sheenRadius / Math.Max(1, bounds.Height), RelativeUnit.Relative),
                        GradientStops =
                        {
                            new GradientStop(Color.FromArgb(surfaceAlpha, spotColor.R, spotColor.G, spotColor.B), 0.0),
                            new GradientStop(Color.FromArgb(0, spotColor.R, spotColor.G, spotColor.B), 1.0)
                        }
                    };

                    context.DrawRectangle(surfaceRadial, null, insetRect, corner, corner);
                }
            }

            // 3. Base border (Normal or persistent Selected border)
            if (IsSelected)
            {
                if (IsGlowEnabled)
                {
                    byte rimAlpha = (byte)Math.Clamp(Math.Round(56 * Math.Max(0.45, clampedIntensity)), 20, 90);
                    var outerRimPen = new Pen(new SolidColorBrush(Color.FromArgb(rimAlpha, spotColor.R, spotColor.G, spotColor.B)), 3.0);
                    context.DrawRectangle(null, outerRimPen, insetRect.Deflate(0.5), corner, corner);
                }

                IBrush selectedBrush = SelectedBorderBrush ?? new SolidColorBrush(Color.Parse("#E5E5E5"));
                var selectedPen = new Pen(selectedBrush, thickness + 0.45);
                context.DrawRectangle(null, selectedPen, insetRect, corner, corner);
            }
            else if (NormalBorderBrush != null)
            {
                var basePen = new Pen(NormalBorderBrush, thickness);
                context.DrawRectangle(null, basePen, insetRect, corner, corner);
            }

            // 4. Concentrated cursor-tracking perimeter spotlight arc (tight falloff so only nearest edge lights up)
            if (IsGlowEnabled && _hoverAlpha > 0.01 && clampedIntensity > 0.01)
            {
                byte peakAlpha = (byte)Math.Clamp(Math.Round(255 * Math.Min(1.0, clampedIntensity * 1.15) * _hoverAlpha), 0, 255);
                byte midAlpha = (byte)Math.Clamp(Math.Round(115 * clampedIntensity * _hoverAlpha), 0, 255);
                byte tailAlpha = (byte)Math.Clamp(Math.Round(22 * clampedIntensity * _hoverAlpha), 0, 255);

                var relativeCenter = new RelativePoint(
                    Math.Clamp(_pointerPosition.X / bounds.Width, 0, 1),
                    Math.Clamp(_pointerPosition.Y / bounds.Height, 0, 1),
                    RelativeUnit.Relative);

                double borderRadius = Math.Clamp(SpotlightRadius * 0.78, 65, 130);
                var borderRadial = new RadialGradientBrush
                {
                    Center = relativeCenter,
                    GradientOrigin = relativeCenter,
                    RadiusX = new RelativeScalar(borderRadius / Math.Max(1, bounds.Width), RelativeUnit.Relative),
                    RadiusY = new RelativeScalar(borderRadius / Math.Max(1, bounds.Height), RelativeUnit.Relative),
                    GradientStops =
                    {
                        new GradientStop(Color.FromArgb(peakAlpha, spotColor.R, spotColor.G, spotColor.B), 0.0),
                        new GradientStop(Color.FromArgb(midAlpha, spotColor.R, spotColor.G, spotColor.B), 0.36),
                        new GradientStop(Color.FromArgb(tailAlpha, spotColor.R, spotColor.G, spotColor.B), 0.72),
                        new GradientStop(Color.FromArgb(0, spotColor.R, spotColor.G, spotColor.B), 1.0)
                    }
                };

                var spotlightPen = new Pen(borderRadial, thickness + 0.75);
                context.DrawRectangle(null, spotlightPen, insetRect, corner, corner);
            }

            // 5. Brief tactile press highlight overlay
            if (_isPressed)
            {
                context.DrawRectangle(new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)), null, insetRect, corner, corner);
            }
        }
    }
}
