using System.Windows;
using System.Windows.Interop;
using FloatingIsland.App.Animation;
using FloatingIsland.App.ViewModels;
using FloatingIsland.Platform.Windowing;

namespace FloatingIsland.App.Views;

public partial class IncomingPopupWindow : Window
{
    private readonly IncomingPopupViewModel _viewModel;
    private readonly SpringAnimator _animator = new();
    private IntPtr _hwnd;
    private bool _isShowing;

    public IncomingPopupWindow(IncomingPopupViewModel viewModel)
    {
        _viewModel = viewModel;
        DataContext = _viewModel;
        InitializeComponent();

        _animator.Register("Y", -16.0, v => SlideTransform.Y = v, stiffness: 360.0, damping: 28.0);
        _animator.Register("Opacity", 0.0, v =>
        {
            PopupCard.Opacity = Math.Clamp(v, 0.0, 1.0);
            if (!_isShowing && v <= 0.02 && Visibility == Visibility.Visible)
                Visibility = Visibility.Collapsed;
        }, stiffness: 400.0, damping: 32.0);

        _viewModel.RequestClosePopup += () =>
        {
            Dispatcher.BeginInvoke(HidePopupAnimated);
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        WindowActivationHelper.SetNoActivateToolWindow(_hwnd);
    }

    public void PositionBelowNotchPixels(int notchCenterXPx, int notchBottomPx, double dpiScale)
    {
        double scale = dpiScale > 0 ? dpiScale : 1.0;
        double widthDip = ActualWidth > 0 ? ActualWidth : Width;
        int popupWidthPx = (int)Math.Round(widthDip * scale);
        int xPx = notchCenterXPx - popupWidthPx / 2;
        int yPx = notchBottomPx + (int)Math.Round(8.0 * scale);

        if (_hwnd != IntPtr.Zero)
        {
            WindowActivationHelper.SetWindowPositionPixels(_hwnd, xPx, yPx);
        }
        else
        {
            Left = xPx / scale;
            Top = yPx / scale;
        }
    }

    public void ShowPopup(int notchCenterXPx, int notchBottomPx, double dpiScale)
    {
        _isShowing = true;
        Visibility = Visibility.Visible;
        PositionBelowNotchPixels(notchCenterXPx, notchBottomPx, dpiScale);

        _animator.SnapTo("Y", -16.0);
        _animator.SnapTo("Opacity", 0.0);
        _animator.AnimateTo("Y", 0.0);
        _animator.AnimateTo("Opacity", 1.0);
    }

    private void HidePopupAnimated()
    {
        _isShowing = false;
        _animator.AnimateTo("Y", -14.0);
        _animator.AnimateTo("Opacity", 0.0);
    }

    protected override void OnClosed(EventArgs e)
    {
        _animator.Dispose();
        base.OnClosed(e);
    }
}
