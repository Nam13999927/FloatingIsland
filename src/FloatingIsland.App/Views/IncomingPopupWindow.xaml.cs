using System.Windows;
using System.Windows.Interop;
using FloatingIsland.App.ViewModels;
using FloatingIsland.Platform.Windowing;

namespace FloatingIsland.App.Views;

public partial class IncomingPopupWindow : Window
{
    private readonly IncomingPopupViewModel _viewModel;

    public IncomingPopupWindow(IncomingPopupViewModel viewModel)
    {
        _viewModel = viewModel;
        DataContext = _viewModel;
        InitializeComponent();

        _viewModel.RequestClosePopup += () =>
        {
            Dispatcher.BeginInvoke(() => Visibility = Visibility.Collapsed);
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowActivationHelper.SetNoActivateToolWindow(new WindowInteropHelper(this).Handle);
    }

    public void PositionBelowNotch(double notchCenterXDip, double notchBottomDip)
    {
        Left = notchCenterXDip - ActualWidth / 2.0;
        if (double.IsNaN(Left) || ActualWidth <= 0)
            Left = notchCenterXDip - Width / 2.0;
        Top = notchBottomDip + 8.0;
    }

    public void ShowPopup(double notchCenterXDip, double notchBottomDip)
    {
        Visibility = Visibility.Visible;
        PositionBelowNotch(notchCenterXDip, notchBottomDip);
    }
}
