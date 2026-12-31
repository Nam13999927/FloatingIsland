using System.Windows;
using System.Windows.Media;

namespace FloatingIsland.App.Controls;

internal sealed class LyricTokenVisual
{
    private double _lastTxX = double.NaN;
    private double _lastTxY = double.NaN;
    private TranslateTransform? _cachedTx;

    public GlyphRun[]? GlyphRuns { get; }
    public FormattedText? FallbackText { get; }

    public LyricTokenVisual(GlyphRun[]? glyphRuns, FormattedText? fallbackText)
    {
        GlyphRuns = glyphRuns;
        FallbackText = fallbackText;
    }

    public TranslateTransform GetTranslateTransform(double x, double y)
    {
        if (_cachedTx is null || Math.Abs(_lastTxX - x) > 0.001 || Math.Abs(_lastTxY - y) > 0.001)
        {
            _lastTxX = x;
            _lastTxY = y;
            var tx = new TranslateTransform(x, y);
            tx.Freeze();
            _cachedTx = tx;
        }
        return _cachedTx;
    }
}

/// <summary>
/// Extracts lightweight immutable <see cref="GlyphRun"/> arrays from plain white
/// <see cref="FormattedText"/> tokens and renders them directly with a 256-entry
/// pre-frozen white alpha LUT or local <see cref="LinearGradientBrush"/> wipe —
/// eliminating per-word <see cref="DrawingContext.PushOpacityMask"/> and
/// <see cref="DrawingContext.PushOpacity"/> layers.
/// </summary>
internal static class LyricGlyphRunHelper
{
    private static readonly SolidColorBrush[] WhiteAlphaBrushes = BuildWhiteAlphaLut();

    private static SolidColorBrush[] BuildWhiteAlphaLut()
    {
        var lut = new SolidColorBrush[256];
        for (int i = 0; i < 256; i++)
        {
            var brush = new SolidColorBrush(Color.FromArgb((byte)i, 255, 255, 255));
            brush.Freeze();
            lut[i] = brush;
        }
        return lut;
    }

    public static SolidColorBrush GetFrozenWhiteAlphaBrush(double opacity)
    {
        if (!double.IsFinite(opacity))
            return WhiteAlphaBrushes[0];
        int index = Math.Clamp((int)Math.Round(opacity * 255.0), 0, 255);
        return WhiteAlphaBrushes[index];
    }

    public static LyricTokenVisual Extract(FormattedText formattedText)
    {
        var group = new DrawingGroup();
        using (var dc = group.Open())
            dc.DrawText(formattedText, new Point(0.0, 0.0));

        if (TryExtractPlainGlyphRuns(group, out var runs) && runs is { Length: > 0 })
            return new LyricTokenVisual(runs, null);

        return new LyricTokenVisual(null, formattedText);
    }

    internal static bool TryExtractPlainGlyphRuns(DrawingGroup group, out GlyphRun[]? runs)
    {
        var collected = new List<GlyphRun>(2);
        if (WalkPlainGlyphRuns(group, collected) && collected.Count > 0)
        {
            runs = collected.ToArray();
            return true;
        }

        runs = null;
        return false;
    }

    private static bool WalkPlainGlyphRuns(DrawingGroup group, List<GlyphRun> collected)
    {
        if (group.Transform is not null && !group.Transform.Value.IsIdentity)
            return false;
        if (group.ClipGeometry is not null || group.OpacityMask is not null || group.BitmapEffect is not null)
            return false;
        if (Math.Abs(group.Opacity - 1.0) >= 0.0001)
            return false;

        var children = group.Children;
        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (child is GlyphRunDrawing grd)
            {
                if (grd.GlyphRun is null)
                    return false;
                if (grd.ForegroundBrush is not SolidColorBrush scb || scb.Color != Colors.White)
                    return false;
                collected.Add(grd.GlyphRun);
            }
            else if (child is DrawingGroup nested)
            {
                if (!WalkPlainGlyphRuns(nested, collected))
                    return false;
            }
            else
            {
                return false;
            }
        }

        return true;
    }

    public static void DrawToken(
        DrawingContext dc,
        LyricTokenVisual visual,
        double drawX,
        double drawY,
        double opacity)
    {
        if (opacity <= 0.002)
            return;

        if (visual.GlyphRuns is { Length: > 0 } runs)
        {
            var brush = GetFrozenWhiteAlphaBrush(opacity);
            bool pushed = Math.Abs(drawX) >= 0.001 || Math.Abs(drawY) >= 0.001;
            if (pushed)
                dc.PushTransform(visual.GetTranslateTransform(drawX, drawY));
            for (int i = 0; i < runs.Length; i++)
                dc.DrawGlyphRun(brush, runs[i]);
            if (pushed)
                dc.Pop();
            return;
        }

        if (visual.FallbackText is { } fallback)
        {
            if (opacity < 0.999)
            {
                dc.PushOpacity(opacity);
                dc.DrawText(fallback, new Point(drawX, drawY));
                dc.Pop();
            }
            else
            {
                dc.DrawText(fallback, new Point(drawX, drawY));
            }
        }
    }

    public static void DrawWipingToken(
        DrawingContext dc,
        LyricTokenVisual visual,
        double drawX,
        double drawY,
        double litEdgeDip,
        double dimEdgeDip,
        double sungOpacity,
        double unsungOpacity,
        double fallbackOpacity)
    {
        if (visual.GlyphRuns is { Length: > 0 } runs)
        {
            var wipeBrush = LyricWipeBrushHelper.CreateFrozenWipeBrush(
                litEdgeDip,
                dimEdgeDip,
                sungOpacity,
                unsungOpacity);
            if (wipeBrush is not null)
            {
                bool pushed = Math.Abs(drawX) >= 0.001 || Math.Abs(drawY) >= 0.001;
                if (pushed)
                    dc.PushTransform(visual.GetTranslateTransform(drawX, drawY));
                for (int i = 0; i < runs.Length; i++)
                    dc.DrawGlyphRun(wipeBrush, runs[i]);
                if (pushed)
                    dc.Pop();
                return;
            }
        }

        DrawToken(dc, visual, drawX, drawY, fallbackOpacity);
    }
}
