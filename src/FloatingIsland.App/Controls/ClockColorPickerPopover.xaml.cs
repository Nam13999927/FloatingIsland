using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FloatingIsland.Core.Theme;

namespace FloatingIsland.App.Controls;

public partial class ClockColorPickerPopover : UserControl
{
    public static readonly DependencyProperty ColorHexProperty = DependencyProperty.Register(
        nameof(ColorHex),
        typeof(string),
        typeof(ClockColorPickerPopover),
        new FrameworkPropertyMetadata(
            ClockFaceMath.DefaultColorHex,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            OnColorHexChanged));

    public static readonly DependencyProperty IsColorContrastClampedProperty = DependencyProperty.Register(
        nameof(IsColorContrastClamped),
        typeof(bool),
        typeof(ClockColorPickerPopover),
        new PropertyMetadata(false));

    public static readonly DependencyProperty IsOpenProperty = DependencyProperty.Register(
        nameof(IsOpen),
        typeof(bool),
        typeof(ClockColorPickerPopover),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty PlacementTargetProperty = DependencyProperty.Register(
        nameof(PlacementTarget),
        typeof(UIElement),
        typeof(ClockColorPickerPopover),
        new PropertyMetadata(null));

    public static readonly DependencyProperty ResetCommandProperty = DependencyProperty.Register(
        nameof(ResetCommand),
        typeof(ICommand),
        typeof(ClockColorPickerPopover),
        new PropertyMetadata(null));

    private double _hue;
    private double _saturation;
    private double _value = 1.0;
    private bool _isUpdatingInternals;
    private bool _isDraggingSv;
    private DateTimeOffset _lastClosedUtc = DateTimeOffset.MinValue;

    public string ColorHex
    {
        get => (string)GetValue(ColorHexProperty);
        set => SetValue(ColorHexProperty, value);
    }

    public bool IsColorContrastClamped
    {
        get => (bool)GetValue(IsColorContrastClampedProperty);
        set => SetValue(IsColorContrastClampedProperty, value);
    }

    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public UIElement? PlacementTarget
    {
        get => (UIElement?)GetValue(PlacementTargetProperty);
        set => SetValue(PlacementTargetProperty, value);
    }

    public ICommand? ResetCommand
    {
        get => (ICommand?)GetValue(ResetCommandProperty);
        set => SetValue(ResetCommandProperty, value);
    }

    public ClockColorPickerPopover()
    {
        InitializeComponent();
        SyncFromHex(ColorHex);
    }

    public void ToggleFromTrigger(UIElement target)
    {
        PlacementTarget = target;
        if (IsOpen)
        {
            IsOpen = false;
            return;
        }

        // With StaysOpen=False, clicking the trigger button closes the popup just before Click fires.
        if ((DateTimeOffset.UtcNow - _lastClosedUtc).TotalMilliseconds < 180)
            return;

        IsOpen = true;
    }

    private static void OnColorHexChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ClockColorPickerPopover picker && !picker._isUpdatingInternals)
            picker.SyncFromHex(e.NewValue as string);
    }

    private void ColorPopup_Opened(object? sender, EventArgs e)
    {
        SyncFromHex(ColorHex);
        SvSurface.Focus();
    }

    private void ColorPopup_Closed(object? sender, EventArgs e)
    {
        _lastClosedUtc = DateTimeOffset.UtcNow;
        if (_isDraggingSv)
        {
            _isDraggingSv = false;
            SvSurface.ReleaseMouseCapture();
        }
        HexErrorText.Visibility = Visibility.Collapsed;
    }

    private void PopupBorder_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            IsOpen = false;
            PlacementTarget?.Focus();
            e.Handled = true;
        }
    }

    private void SvSurface_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isDraggingSv = true;
        SvSurface.Focus();
        SvSurface.CaptureMouse();
        UpdateSvFromPoint(e.GetPosition(SvSurface));
        e.Handled = true;
    }

    private void SvSurface_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDraggingSv)
            return;

        UpdateSvFromPoint(e.GetPosition(SvSurface));
        e.Handled = true;
    }

    private void SvSurface_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDraggingSv)
            return;

        _isDraggingSv = false;
        SvSurface.ReleaseMouseCapture();
        UpdateSvFromPoint(e.GetPosition(SvSurface));
        e.Handled = true;
    }

    private void SvSurface_LostMouseCapture(object sender, MouseEventArgs e)
    {
        _isDraggingSv = false;
    }

    private void SvSurface_KeyDown(object sender, KeyEventArgs e)
    {
        const double step = 0.05;
        bool handled = true;
        switch (e.Key)
        {
            case Key.Left:
                _saturation = Math.Clamp(_saturation - step, 0.0, 1.0);
                break;
            case Key.Right:
                _saturation = Math.Clamp(_saturation + step, 0.0, 1.0);
                break;
            case Key.Up:
                _value = Math.Clamp(_value + step, 0.0, 1.0);
                break;
            case Key.Down:
                _value = Math.Clamp(_value - step, 0.0, 1.0);
                break;
            default:
                handled = false;
                break;
        }

        if (handled)
        {
            PushFromHsv();
            e.Handled = true;
        }
    }

    private void HueSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isUpdatingInternals)
            return;

        _hue = Math.Clamp(e.NewValue, 0.0, 360.0);
        if (_hue >= 360.0)
            _hue = 0.0;

        UpdateSvBackdrop();
        PushFromHsv();
    }

    private void HexInputBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isUpdatingInternals)
            return;

        string raw = (HexInputBox.Text ?? string.Empty).Trim();
        if (ClockFaceMath.TryParseHexColor(raw, out var parsed))
        {
            HexErrorText.Visibility = Visibility.Collapsed;
            string normalized = $"#{parsed.R:X2}{parsed.G:X2}{parsed.B:X2}";
            RgbToHsv(parsed.R, parsed.G, parsed.B, out double h, out double s, out double v);
            if (s > 0.001)
                _hue = h;
            _saturation = s;
            _value = v;

            _isUpdatingInternals = true;
            try
            {
                HueSlider.Value = _hue;
                UpdateSvBackdrop();
                UpdateReticle();
                UpdatePreviewSwatch(parsed.R, parsed.G, parsed.B);
                SetCurrentValue(ColorHexProperty, normalized);
            }
            finally
            {
                _isUpdatingInternals = false;
            }
        }
    }

    private void HexInputBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitHexText();
            e.Handled = true;
        }
    }

    private void HexInputBox_LostFocus(object sender, RoutedEventArgs e)
    {
        CommitHexText();
    }

    private void CommitHexText()
    {
        string raw = (HexInputBox.Text ?? string.Empty).Trim();
        if (raw.Length == 6 && !raw.StartsWith('#'))
            raw = "#" + raw;

        if (ClockFaceMath.TryParseHexColor(raw, out var parsed))
        {
            string normalized = $"#{parsed.R:X2}{parsed.G:X2}{parsed.B:X2}";
            HexErrorText.Visibility = Visibility.Collapsed;
            _isUpdatingInternals = true;
            try
            {
                HexInputBox.Text = normalized;
                SetCurrentValue(ColorHexProperty, normalized);
            }
            finally
            {
                _isUpdatingInternals = false;
            }
            SyncFromHex(normalized);
        }
        else
        {
            HexErrorText.Visibility = Visibility.Visible;
        }
    }

    private void UpdateSvFromPoint(Point pt)
    {
        double w = Math.Max(1.0, SvSurface.ActualWidth > 0 ? SvSurface.ActualWidth : SvSurface.Width);
        double h = Math.Max(1.0, SvSurface.ActualHeight > 0 ? SvSurface.ActualHeight : SvSurface.Height);
        _saturation = Math.Clamp(pt.X / w, 0.0, 1.0);
        _value = Math.Clamp(1.0 - (pt.Y / h), 0.0, 1.0);
        PushFromHsv();
    }

    private void PushFromHsv()
    {
        HsvToRgb(_hue, _saturation, _value, out byte r, out byte g, out byte b);
        string hex = $"#{r:X2}{g:X2}{b:X2}";

        _isUpdatingInternals = true;
        try
        {
            UpdateReticle();
            UpdatePreviewSwatch(r, g, b);
            HexInputBox.Text = hex;
            HexErrorText.Visibility = Visibility.Collapsed;
            SetCurrentValue(ColorHexProperty, hex);
        }
        finally
        {
            _isUpdatingInternals = false;
        }
    }

    private void SyncFromHex(string? hex)
    {
        if (!ClockFaceMath.TryParseHexColor(hex, out var parsed))
            parsed = new ArgbColor(0xFF, 0xFF, 0xFF, 0xFF);

        RgbToHsv(parsed.R, parsed.G, parsed.B, out double h, out double s, out double v);
        if (s > 0.001)
            _hue = h;
        _saturation = s;
        _value = v;

        _isUpdatingInternals = true;
        try
        {
            HueSlider.Value = _hue;
            UpdateSvBackdrop();
            UpdateReticle();
            UpdatePreviewSwatch(parsed.R, parsed.G, parsed.B);
            HexInputBox.Text = $"#{parsed.R:X2}{parsed.G:X2}{parsed.B:X2}";
            HexErrorText.Visibility = Visibility.Collapsed;
        }
        finally
        {
            _isUpdatingInternals = false;
        }
    }

    private void UpdateSvBackdrop()
    {
        HsvToRgb(_hue, 1.0, 1.0, out byte r, out byte g, out byte b);
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        SvSurface.Background = brush;
    }

    private void UpdateReticle()
    {
        double w = SvSurface.ActualWidth > 0 ? SvSurface.ActualWidth : SvSurface.Width;
        double h = SvSurface.ActualHeight > 0 ? SvSurface.ActualHeight : SvSurface.Height;
        Canvas.SetLeft(SvReticle, _saturation * w - SvReticle.Width * 0.5);
        Canvas.SetTop(SvReticle, (1.0 - _value) * h - SvReticle.Height * 0.5);
    }

    private void UpdatePreviewSwatch(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        PreviewSwatch.Background = brush;
    }

    private static void RgbToHsv(byte rByte, byte gByte, byte bByte, out double h, out double s, out double v)
    {
        double r = rByte / 255.0;
        double g = gByte / 255.0;
        double b = bByte / 255.0;

        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double delta = max - min;

        v = max;
        s = max <= 1e-6 ? 0.0 : delta / max;

        if (delta <= 1e-6)
        {
            h = 0.0;
            return;
        }

        if (max == r)
            h = 60.0 * (((g - b) / delta) % 6.0);
        else if (max == g)
            h = 60.0 * (((b - r) / delta) + 2.0);
        else
            h = 60.0 * (((r - g) / delta) + 4.0);

        if (h < 0.0)
            h += 360.0;
    }

    private static void HsvToRgb(double h, double s, double v, out byte r, out byte g, out byte b)
    {
        double hue = ((h % 360.0) + 360.0) % 360.0;
        double c = v * s;
        double x = c * (1.0 - Math.Abs(((hue / 60.0) % 2.0) - 1.0));
        double m = v - c;

        (double rp, double gp, double bp) = hue switch
        {
            < 60.0 => (c, x, 0.0),
            < 120.0 => (x, c, 0.0),
            < 180.0 => (0.0, c, x),
            < 240.0 => (0.0, x, c),
            < 300.0 => (x, 0.0, c),
            _ => (c, 0.0, x)
        };

        r = (byte)Math.Clamp((int)Math.Round((rp + m) * 255.0), 0, 255);
        g = (byte)Math.Clamp((int)Math.Round((gp + m) * 255.0), 0, 255);
        b = (byte)Math.Clamp((int)Math.Round((bp + m) * 255.0), 0, 255);
    }
}
