using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using FloatingIsland.App.ViewModels;
using FloatingIsland.Core.Config;
using FloatingIsland.Platform.Windowing;

namespace FloatingIsland.App.Views;

public partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _viewModel;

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
        WindowActivationHelper.ApplyDarkTitleBar(hwnd);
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

        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or
            Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            e.Handled = true;
            return;
        }

        var parts = new List<string>(5);
        var mods = Keyboard.Modifiers;
        if ((mods & ModifierKeys.Control) != 0) parts.Add("Ctrl");
        if ((mods & ModifierKeys.Alt) != 0) parts.Add("Alt");
        if ((mods & ModifierKeys.Shift) != 0) parts.Add("Shift");
        if ((mods & ModifierKeys.Windows) != 0) parts.Add("Win");
        parts.Add(key.ToString());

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
        _viewModel.ClearTokenBoxRequested -= OnClearTokenBoxRequested;
        _viewModel.Dispose();
        base.OnClosed(e);
    }
}
