using System.Windows;
using System.Windows.Interop;
using FloatingIsland.App.ViewModels;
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

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.ClearTokenBoxRequested -= OnClearTokenBoxRequested;
        _viewModel.Dispose();
        base.OnClosed(e);
    }
}
