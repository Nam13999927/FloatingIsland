using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using FloatingIsland.App.ViewModels;
using FloatingIsland.Core.Config;
using FloatingIsland.Platform.Windowing;

namespace FloatingIsland.App.Views;

public partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _viewModel;
    private HwndSource? _hwndSource;
    private bool _isMaxBtnHovered;
    private bool _isMaxBtnPressed;

    public SettingsWindow(SettingsViewModel viewModel)
    {
        _viewModel = viewModel;
        DataContext = viewModel;
        InitializeComponent();
        _viewModel.ClearTokenBoxRequested += OnClearTokenBoxRequested;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        WindowActivationHelper.ApplyObsidianWindowChrome(hwnd);
        _hwndSource = HwndSource.FromHwnd(hwnd);
        _hwndSource?.AddHook(WndProc);
        UpdateWindowStateVisuals();
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        UpdateWindowStateVisuals();
    }

    private void UpdateWindowStateVisuals()
    {
        if (WindowState == WindowState.Maximized)
        {
            double dpiScale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            double pad = Math.Round(WindowActivationHelper.GetMaximizedFramePaddingPixels() / Math.Max(1.0, dpiScale));
            WindowRootGrid.Margin = new Thickness(pad);
            MaximizeGlyph.Visibility = Visibility.Collapsed;
            RestoreGlyph.Visibility = Visibility.Visible;
            BtnMaximize.ToolTip = "Khôi phục kích thước";
        }
        else
        {
            WindowRootGrid.Margin = new Thickness(0);
            MaximizeGlyph.Visibility = Visibility.Visible;
            RestoreGlyph.Visibility = Visibility.Collapsed;
            BtnMaximize.ToolTip = "Phóng to";
        }
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e) =>
        SystemCommands.MinimizeWindow(this);

    private void MaximizeButton_Click(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized)
            SystemCommands.RestoreWindow(this);
        else
            SystemCommands.MaximizeWindow(this);
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) =>
        SystemCommands.CloseWindow(this);

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WindowActivationHelper.WmNcHitTest)
        {
            int x = unchecked((short)(lParam.ToInt64() & 0xFFFF));
            int y = unchecked((short)((lParam.ToInt64() >> 16) & 0xFFFF));
            if (IsPointOverMaximizeButton(x, y))
            {
                SetMaximizeVisualState(hover: true, pressed: _isMaxBtnPressed);
                handled = true;
                return (IntPtr)WindowActivationHelper.HtMaxButton;
            }
            if (_isMaxBtnHovered)
                SetMaximizeVisualState(hover: false, pressed: false);
        }
        else if (msg == WindowActivationHelper.WmNcLButtonDown)
        {
            if (wParam.ToInt32() == WindowActivationHelper.HtMaxButton)
            {
                _isMaxBtnPressed = true;
                SetMaximizeVisualState(hover: true, pressed: true);
                handled = true;
                return IntPtr.Zero;
            }
        }
        else if (msg == WindowActivationHelper.WmNcLButtonUp)
        {
            if (wParam.ToInt32() == WindowActivationHelper.HtMaxButton && _isMaxBtnPressed)
            {
                _isMaxBtnPressed = false;
                SetMaximizeVisualState(hover: false, pressed: false);
                MaximizeButton_Click(this, new RoutedEventArgs());
                handled = true;
                return IntPtr.Zero;
            }
        }
        else if (msg == WindowActivationHelper.WmNcMouseLeave || msg == WindowActivationHelper.WmMouseLeave)
        {
            if (_isMaxBtnHovered || _isMaxBtnPressed)
            {
                _isMaxBtnPressed = false;
                SetMaximizeVisualState(hover: false, pressed: false);
            }
        }

        return IntPtr.Zero;
    }

    private bool IsPointOverMaximizeButton(int screenX, int screenY)
    {
        if (PresentationSource.FromVisual(BtnMaximize) is null || !BtnMaximize.IsVisible || BtnMaximize.ActualWidth <= 0)
            return false;

        var topLeft = BtnMaximize.PointToScreen(new Point(0, 0));
        var bottomRight = BtnMaximize.PointToScreen(new Point(BtnMaximize.ActualWidth, BtnMaximize.ActualHeight));
        return screenX >= topLeft.X && screenX < bottomRight.X &&
               screenY >= topLeft.Y && screenY < bottomRight.Y;
    }

    private void SetMaximizeVisualState(bool hover, bool pressed)
    {
        _isMaxBtnHovered = hover;

        var bgKey = pressed ? "CardSelectedBgBrush" : hover ? "CardHoverBgBrush" : null;
        BtnMaximize.Background = bgKey is not null && TryFindResource(bgKey) is Brush bg
            ? bg
            : Brushes.Transparent;

        var strokeKey = hover || pressed ? "TextPrimaryBrush" : "TextSecondaryBrush";
        if (TryFindResource(strokeKey) is Brush stroke)
        {
            MaximizeGlyph.Stroke = stroke;
            RestoreGlyph.Stroke = stroke;
        }
    }

    private void OnClearTokenBoxRequested() => TelegramTokenBox.Clear();

    private void TelegramTokenBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is SettingsViewModel vm)
            vm.TelegramTokenInput = TelegramTokenBox.Password;
    }

    private void HotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.Tab or Key.Escape)
            return;

        if ((key is Key.Back or Key.Delete) && Keyboard.Modifiers == ModifierKeys.None && sender is TextBox clearTb)
        {
            if (Equals(clearTb.Tag, "Screenshot"))
            {
                _viewModel.ScreenshotHotkey = string.Empty;
                _viewModel.ScreenshotHotkeyStatus = string.Empty;
            }
            else if (Equals(clearTb.Tag, "Record"))
            {
                _viewModel.RecordHotkey = string.Empty;
                _viewModel.RecordHotkeyStatus = string.Empty;
            }
            e.Handled = true;
            return;
        }

        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or
            Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            e.Handled = true;
            return;
        }

        string keyToken = key switch
        {
            >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(),
            >= Key.NumPad0 and <= Key.NumPad9 => ((int)(key - Key.NumPad0)).ToString(),
            Key.Snapshot => "PrintScreen",
            _ => key.ToString()
        };

        var parts = new List<string>(5);
        var mods = Keyboard.Modifiers;
        if ((mods & ModifierKeys.Control) != 0) parts.Add("Ctrl");
        if ((mods & ModifierKeys.Alt) != 0) parts.Add("Alt");
        if ((mods & ModifierKeys.Shift) != 0) parts.Add("Shift");
        if ((mods & ModifierKeys.Windows) != 0) parts.Add("Win");
        parts.Add(keyToken);

        var candidate = string.Join('+', parts);
        if (HotkeyParser.TryParse(candidate, out var parsed) && sender is TextBox tb)
        {
            if (Equals(tb.Tag, "Screenshot"))
            {
                _viewModel.ScreenshotHotkey = parsed.NormalizedText;
                _viewModel.ScreenshotHotkeyStatus = string.Empty;
            }
            else if (Equals(tb.Tag, "Record"))
            {
                _viewModel.RecordHotkey = parsed.NormalizedText;
                _viewModel.RecordHotkeyStatus = string.Empty;
            }
        }
        e.Handled = true;
    }

    protected override void OnClosed(EventArgs e)
    {
        _hwndSource?.RemoveHook(WndProc);
        _viewModel.ClearTokenBoxRequested -= OnClearTokenBoxRequested;
        _viewModel.Dispose();
        base.OnClosed(e);
    }
}
