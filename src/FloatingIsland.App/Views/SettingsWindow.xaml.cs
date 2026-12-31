using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using FloatingIsland.App.ViewModels;
using FloatingIsland.Core.Config;
using FloatingIsland.Platform.Windowing;

namespace FloatingIsland.App.Views;

public partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _viewModel;
    private readonly DispatcherTimer _clockPreviewTimer;
    private HwndSource? _hwndSource;
    private bool _isMaxBtnHovered;
    private bool _isMaxBtnPressed;

    public SettingsWindow(SettingsViewModel viewModel)
    {
        _viewModel = viewModel;
        DataContext = viewModel;
        InitializeComponent();
        _viewModel.ClearTokenBoxRequested += OnClearTokenBoxRequested;
        _viewModel.NavigationChanged += OnNavigationChanged;

        _clockPreviewTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clockPreviewTimer.Tick += (_, _) => _viewModel.RefreshClockPreviewTime();
        Loaded += OnWindowLoaded;
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        _viewModel.SyncAccessibilityState();
        _viewModel.RefreshClockPreviewTime();
        _clockPreviewTimer.Start();
    }

    private void OnNavigationChanged()
    {
        if (ContentScrollViewer is not null)
            ContentScrollViewer.ScrollToTop();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && !IsFocusedInsideHotkeyBox())
        {
            SearchTextBox?.Focus();
            SearchTextBox?.SelectAll();
            e.Handled = true;
            return;
        }

        if (key == Key.Escape)
        {
            if (ClockColorPickerPopover?.IsOpen == true)
            {
                ClockColorPickerPopover.IsOpen = false;
                CustomClockColorButton?.Focus();
                e.Handled = true;
                return;
            }

            if (IsFocusedInsideOpenComboBox() || IsFocusedInsideHotkeyBox())
            {
                base.OnPreviewKeyDown(e);
                return;
            }

            if (!string.IsNullOrEmpty(_viewModel.SearchQuery))
            {
                _viewModel.ClearSearchCommand.Execute(null);
                e.Handled = true;
                return;
            }

            if (_viewModel.IsInSubPage)
            {
                _viewModel.NavigateBackCommand.Execute(null);
                e.Handled = true;
                return;
            }
        }

        base.OnPreviewKeyDown(e);
    }

    internal static bool IsElementInsideOpenComboBox(DependencyObject? element, DependencyObject? mouseCaptured = null)
    {
        if (mouseCaptured is ComboBox { IsDropDownOpen: true })
            return true;

        DependencyObject? current = element;
        while (current is not null)
        {
            if (current is ComboBox { IsDropDownOpen: true })
                return true;

            if (current is ComboBoxItem item &&
                ItemsControl.ItemsControlFromItemContainer(item) is ComboBox { IsDropDownOpen: true })
                return true;

            if (current is System.Windows.Controls.Primitives.Popup { PlacementTarget: DependencyObject target })
            {
                current = target;
                continue;
            }

            DependencyObject? parent = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : null;
            current = parent ?? LogicalTreeHelper.GetParent(current);
        }

        return false;
    }

    private static bool IsFocusedInsideOpenComboBox() =>
        IsElementInsideOpenComboBox(
            Keyboard.FocusedElement as DependencyObject,
            Mouse.Captured as DependencyObject);

    private static bool IsFocusedInsideHotkeyBox() =>
        Keyboard.FocusedElement is TextBox tb &&
        (Equals(tb.Tag, "Screenshot") || Equals(tb.Tag, "Record"));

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

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (WindowState == WindowState.Maximized)
            UpdateWindowStateVisuals();
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        SetMaximizeVisualState(hover: false, pressed: false);
    }

    private void UpdateWindowStateVisuals()
    {
        if (WindowState == WindowState.Maximized)
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            var (padXPx, padYPx) = WindowActivationHelper.GetMaximizedFramePaddingPixels(
                (uint)Math.Round(dpi.PixelsPerInchX),
                (uint)Math.Round(dpi.PixelsPerInchY));
            double padX = Math.Round(padXPx / Math.Max(1.0, dpi.DpiScaleX));
            double padY = Math.Round(padYPx / Math.Max(1.0, dpi.DpiScaleY));
            WindowRootGrid.Margin = new Thickness(padX, padY, padX, padY);
            if (WindowChrome.GetWindowChrome(this) is { } chrome)
                chrome.CaptionHeight = 40.0 + padY;
            MaximizeGlyph.Visibility = Visibility.Collapsed;
            RestoreGlyph.Visibility = Visibility.Visible;
            BtnMaximize.ToolTip = "Khôi phục kích thước";
            System.Windows.Automation.AutomationProperties.SetName(BtnMaximize, "Khôi phục kích thước");
        }
        else
        {
            WindowRootGrid.Margin = new Thickness(0);
            if (WindowChrome.GetWindowChrome(this) is { } chrome)
                chrome.CaptionHeight = 40.0;
            MaximizeGlyph.Visibility = Visibility.Visible;
            RestoreGlyph.Visibility = Visibility.Collapsed;
            BtnMaximize.ToolTip = "Phóng to";
            System.Windows.Automation.AutomationProperties.SetName(BtnMaximize, "Phóng to");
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
                bool pressed = _isMaxBtnPressed && WindowActivationHelper.IsAnyMouseButtonDown();
                SetMaximizeVisualState(hover: true, pressed: pressed);
                handled = true;
                return (IntPtr)WindowActivationHelper.HtMaxButton;
            }
            if (_isMaxBtnHovered || _isMaxBtnPressed)
                SetMaximizeVisualState(hover: false, pressed: false);
        }
        else if (msg == WindowActivationHelper.WmNcLButtonDown)
        {
            if (wParam.ToInt32() == WindowActivationHelper.HtMaxButton)
            {
                SetMaximizeVisualState(hover: true, pressed: true);
                handled = true;
                return IntPtr.Zero;
            }
        }
        else if (msg == WindowActivationHelper.WmNcLButtonUp)
        {
            if (wParam.ToInt32() == WindowActivationHelper.HtMaxButton && _isMaxBtnPressed)
            {
                SetMaximizeVisualState(hover: false, pressed: false);
                MaximizeButton_Click(this, new RoutedEventArgs());
                handled = true;
                return IntPtr.Zero;
            }
        }
        else if (msg == WindowActivationHelper.WmNcLButtonDblClk)
        {
            if (wParam.ToInt32() == WindowActivationHelper.HtMaxButton)
            {
                SetMaximizeVisualState(hover: false, pressed: false);
                MaximizeButton_Click(this, new RoutedEventArgs());
                handled = true;
                return IntPtr.Zero;
            }
        }
        else if (msg == WindowActivationHelper.WmNcMouseLeave || msg == WindowActivationHelper.WmMouseLeave)
        {
            if (_isMaxBtnHovered || _isMaxBtnPressed)
                SetMaximizeVisualState(hover: false, pressed: false);
        }

        return IntPtr.Zero;
    }

    private bool IsPointOverMaximizeButton(int screenX, int screenY)
    {
        if (PresentationSource.FromVisual(BtnMaximize) is null || !BtnMaximize.IsVisible || BtnMaximize.ActualWidth <= 0)
            return false;

        var topLeft = BtnMaximize.PointToScreen(new Point(0, 0));
        var bottomRight = BtnMaximize.PointToScreen(new Point(BtnMaximize.ActualWidth, BtnMaximize.ActualHeight));
        double minY = topLeft.Y;
        if (WindowState == WindowState.Normal)
        {
            double resizeBorderTop = WindowChrome.GetWindowChrome(this)?.ResizeBorderThickness.Top ?? 6.0;
            minY += resizeBorderTop * VisualTreeHelper.GetDpi(this).DpiScaleY;
        }
        return screenX >= topLeft.X && screenX < bottomRight.X &&
               screenY >= minY && screenY < bottomRight.Y;
    }

    private void SetMaximizeVisualState(bool hover, bool pressed)
    {
        if (_isMaxBtnHovered == hover && _isMaxBtnPressed == pressed)
            return;
        _isMaxBtnHovered = hover;
        _isMaxBtnPressed = pressed;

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

    private void BatteryRuleIcon_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Shapes.Path path && path.Tag is string key && TryFindResource(key) is Geometry geo)
            path.Data = geo;
    }

    private void ImportCustomBatteryDriver_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Chọn file driver pin JSON",
            Filter = "JSON files (*.json)|*.json|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dlg.ShowDialog(this) == true)
        {
            _viewModel.ImportCustomDriverFromPath(dlg.FileName);
        }
    }

    private void CustomClockColorButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is UIElement trigger)
            ClockColorPickerPopover.ToggleFromTrigger(trigger);
    }

    private void ClockStyleGrid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (ClockStyleGrid is null || ClockStyleGrid.Items.Count == 0)
            return;

        int delta = e.Key switch
        {
            Key.Left => -1,
            Key.Right => 1,
            Key.Up => -4,
            Key.Down => 4,
            _ => 0
        };
        if (delta == 0)
            return;

        int count = ClockStyleGrid.Items.Count;
        int currentIndex = -1;
        for (int i = 0; i < count; i++)
        {
            if (ClockStyleGrid.ItemContainerGenerator.ContainerFromIndex(i) is DependencyObject container &&
                container is UIElement el &&
                el.IsKeyboardFocusWithin)
            {
                currentIndex = i;
                break;
            }
        }

        if (currentIndex < 0)
            return;

        int nextIndex = currentIndex + delta;
        if (nextIndex < 0 || nextIndex >= count)
        {
            e.Handled = true;
            return;
        }

        if (ClockStyleGrid.ItemContainerGenerator.ContainerFromIndex(nextIndex) is ContentPresenter presenter)
        {
            presenter.UpdateLayout();
            var target = FindFirstFocusableButton(presenter);
            target?.Focus();
            e.Handled = true;
        }
    }

    private static Button? FindFirstFocusableButton(DependencyObject root)
    {
        if (root is Button { Focusable: true } btn)
            return btn;

        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var found = FindFirstFocusableButton(VisualTreeHelper.GetChild(root, i));
            if (found is not null)
                return found;
        }

        return null;
    }

    protected override void OnClosed(EventArgs e)
    {
        _clockPreviewTimer.Stop();
        Loaded -= OnWindowLoaded;
        if (ClockColorPickerPopover is not null)
            ClockColorPickerPopover.IsOpen = false;
        _hwndSource?.RemoveHook(WndProc);
        _hwndSource = null;
        _viewModel.ClearTokenBoxRequested -= OnClearTokenBoxRequested;
        _viewModel.NavigationChanged -= OnNavigationChanged;
        DataContext = null;
        _viewModel.Dispose();
        base.OnClosed(e);
    }
}
