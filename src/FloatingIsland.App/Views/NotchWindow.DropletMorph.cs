using System.Windows;
using FloatingIsland.Core.Notch;
using FloatingIsland.Core.Theme;

namespace FloatingIsland.App.Views;

public partial class NotchWindow
{
    private (LogicalRect MainCanvasDip, LogicalRect SatCanvasDip) ComputeMainAndSatCanvasRects()
    {
        double mainRawLeft = (BaseLayoutWidth - _curW) / 2.0;
        var mainRawRect = new LogicalRect(mainRawLeft, _curTopOffset, _curW, _curH);
        var mainCanvasDip = IslandScaleCalculator.ScaleRectAroundTopCenter(
            mainRawRect, _curMainScale, BaseLayoutWidth, FixedCanvasWidth);

        double satScale = _scaleProfile.CollapsedScale;
        double satScaledW = _curSatW * _curSatScale;
        double satScaledH = _curSatH * _curSatScale;
        double satRawLeft = _curSatX + (_curSatW - satScaledW) / 2.0;
        double satRawTop = _curSatY + (_curSatH - satScaledH) / 2.0;
        var satCanvasDip = IslandScaleCalculator.ScaleRectAroundTopCenter(
            new LogicalRect(satRawLeft, satRawTop, satScaledW, satScaledH),
            satScale, BaseLayoutWidth, FixedCanvasWidth);

        return (mainCanvasDip, satCanvasDip);
    }

    private (double Left, double Right, double Width, double Top, double Bottom, double Height, double Corner) GetMainBoundsInSatRaw(LogicalRect mainCanvasDip)
    {
        double satScale = Math.Max(0.5, _scaleProfile.CollapsedScale);
        double baseCenterX = BaseLayoutWidth / 2.0;
        double canvasCenterX = FixedCanvasWidth / 2.0;
        double left = baseCenterX + (mainCanvasDip.Left - canvasCenterX) / satScale;
        double right = baseCenterX + (mainCanvasDip.Right - canvasCenterX) / satScale;
        double width = mainCanvasDip.Width / satScale;
        double top = mainCanvasDip.Top / satScale;
        double bottom = mainCanvasDip.Bottom / satScale;
        double height = mainCanvasDip.Height / satScale;
        double corner = (Chrome.CornerRadius * _curMainScale) / satScale;
        return (left, right, width, top, bottom, height, corner);
    }

    private void SyncSatelliteContentOpacity()
    {
        if (SatelliteContentHost is null)
            return;

        if (!ShouldUseDropletMorph() || _viewModel.IsSatelliteAutoHidden)
        {
            SatelliteContentHost.Opacity = 1.0;
            return;
        }

        double satScale = Math.Max(0.5, _scaleProfile.CollapsedScale);
        var (mainCanvasDip, satCanvasDip) = ComputeMainAndSatCanvasRects();
        double gapDip = (satCanvasDip.Left - mainCanvasDip.Right) / satScale;
        double gate = LiquidGlassMath.ComputeDropletContentVisibility(gapDip, satCanvasDip.Width / satScale);
        SatelliteContentHost.Opacity = Math.Clamp(_curSatContentOpacity * gate, 0.0, 1.0);
    }

    private void FinishSatelliteExit()
    {
        _satExiting = false;
        _animator.SnapTo("SatOpacity", 0.0);
        _animator.SnapTo("SatContentOpacity", 0.0);
        SatelliteContainer.Opacity = 0.0;
        SatelliteContainer.Visibility = Visibility.Collapsed;
    }

    private void BeginDropletExit()
    {
        _satExiting = true;
        var (mainCanvasDip, _) = ComputeMainAndSatCanvasRects();
        var mainRaw = GetMainBoundsInSatRaw(mainCanvasDip);
        double satScale = Math.Max(0.5, _scaleProfile.CollapsedScale);
        double targetMainHInSatRaw = (_targetH * _targetMainScale) / satScale;
        _dropletExitTargetH = LiquidGlassMath.ComputeDropletExitTargetHeightDip(_curSatH, mainRaw.Height, targetMainHInSatRaw);
        double dropletW = LiquidGlassMath.ComputeDropletContractedWidthDip(_dropletExitTargetH, _curSatW, mainRaw.Width);
        _dropletExitTargetX = LiquidGlassMath.ComputeSatelliteMorphExitX(mainRaw.Right, dropletW, mainRaw.Width, mainRaw.Corner);
        double targetTop = LiquidGlassMath.ComputeDropletExitTargetTopDip(
            _curSatY,
            _dropletExitTargetH,
            mainRaw.Top,
            mainRaw.Height);

        using (_animator.BeginBatch())
        {
            _animator.AnimateTo("SatOpacity", 1.0);
            _animator.AnimateTo("SatContentOpacity", 0.0);
            _animator.AnimateTo("SatWidth", dropletW);
            _animator.AnimateTo("SatHeight", _dropletExitTargetH);
            _animator.AnimateTo("SatScale", 0.80);
            _animator.AnimateTo("SatCorner", _dropletExitTargetH / 2.0);
            _animator.AnimateTo("SatX", _dropletExitTargetX);
            _animator.AnimateTo("SatTop", targetTop);
        }
    }

    private void LockSatelliteTargetBounds(double targetW, double targetH, double targetY)
    {
        double hitPad = PillLayoutMath.SatelliteHitHorizontalPad;
        double hitW = Math.Max(4.0, targetW + hitPad * 2.0);
        double hitH = Math.Max(PillLayoutMath.AutoHiddenSatelliteMinHitHeight, targetY + targetH);
        if (Math.Abs(SatelliteHitStrip.Width - hitW) > 0.1)
            SatelliteHitStrip.Width = hitW;
        if (Math.Abs(SatelliteHitStrip.Height - hitH) > 0.1)
            SatelliteHitStrip.Height = hitH;

        if (Math.Abs(SatelliteContentHost.Width - targetW) > 0.1)
            SatelliteContentHost.Width = targetW;
        if (Math.Abs(SatelliteContentHost.Height - targetH) > 0.1)
            SatelliteContentHost.Height = targetH;
    }

    private void BeginSatelliteRevealAnimation()
    {
        SatelliteShadowLayer.Opacity = _pendingSatIsAutoHidden ? 0.0 : 1.0;
        SatelliteChrome.Opacity = _pendingSatIsAutoHidden ? 0.0 : 1.0;

        _satHitTestable = true;
        SatelliteContainer.IsHitTestVisible = true;
        SatelliteContainer.Visibility = Visibility.Visible;
        LockSatelliteTargetBounds(_pendingSatTargetW, _pendingSatTargetH, _pendingSatTargetTop);

        bool useDroplet = ShouldUseDropletMorph() && !_pendingSatIsAutoHidden;
        if (useDroplet)
        {
            var (mainCanvasDip, _) = ComputeMainAndSatCanvasRects();
            var mainRaw = GetMainBoundsInSatRaw(mainCanvasDip);
            double dropletW = LiquidGlassMath.ComputeDropletContractedWidthDip(_pendingSatTargetH, _pendingSatTargetW, mainRaw.Width);
            double spawnX = LiquidGlassMath.ComputeSatelliteMorphSpawnX(mainRaw.Right, dropletW, mainRaw.Width, mainRaw.Corner);
            _animator.SnapTo("SatX", spawnX);
            _animator.SnapTo("SatTop", _pendingSatTargetTop);
            _animator.SnapTo("SatWidth", dropletW);
            _animator.SnapTo("SatHeight", _pendingSatTargetH);
            _animator.SnapTo("SatCorner", _pendingSatTargetCorner);
            _animator.SnapTo("SatScale", 0.80);
            _animator.SnapTo("SatOpacity", 1.0);
            _animator.SnapTo("SatContentOpacity", 0.0);
        }
        else
        {
            _animator.SnapTo("SatX", _pendingSatTargetX - 4.0);
            _animator.SnapTo("SatTop", _pendingSatTargetTop);
            _animator.SnapTo("SatWidth", _pendingSatTargetW);
            _animator.SnapTo("SatHeight", _pendingSatTargetH);
            _animator.SnapTo("SatCorner", _pendingSatTargetCorner);
            _animator.SnapTo("SatScale", 0.96);
            _animator.SnapTo("SatContentOpacity", 1.0);
        }

        using (_animator.BeginBatch())
        {
            _animator.AnimateTo("SatX", _pendingSatTargetX);
            _animator.AnimateTo("SatTop", _pendingSatTargetTop);
            _animator.AnimateTo("SatWidth", _pendingSatTargetW);
            _animator.AnimateTo("SatHeight", _pendingSatTargetH);
            _animator.AnimateTo("SatCorner", _pendingSatTargetCorner);
            _animator.AnimateTo("SatScale", 1.0);
            _animator.AnimateTo("SatOpacity", 1.0);
            _animator.AnimateTo("SatContentOpacity", 1.0);
        }
        _satWasVisible = true;
    }
}
