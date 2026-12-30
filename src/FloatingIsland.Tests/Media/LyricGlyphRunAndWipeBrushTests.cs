using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Media;
using FloatingIsland.App.Controls;

namespace FloatingIsland.Tests.Media;

public sealed class LyricGlyphRunAndWipeBrushTests
{
    [Fact]
    public void CreateFrozenWipeBrush_ValidInputs_ReturnsFrozenLocalGradientWithPremultipliedStops()
    {
        RunOnStaThread(() =>
        {
            var brush = LyricWipeBrushHelper.CreateFrozenWipeBrush(
                litEdgeDip: 12.0,
                dimEdgeDip: 28.0,
                sungOpacity: 0.8,
                unsungOpacity: 0.25);

            Assert.NotNull(brush);
            Assert.True(brush!.IsFrozen);
            Assert.Equal(BrushMappingMode.Absolute, brush.MappingMode);
            Assert.Equal(new Point(12.0, 0.0), brush.StartPoint);
            Assert.Equal(new Point(28.0, 0.0), brush.EndPoint);
            Assert.Equal(2, brush.GradientStops.Count);
            Assert.Equal(0.0, brush.GradientStops[0].Offset, 6);
            Assert.Equal(Color.FromArgb(204, 255, 255, 255), brush.GradientStops[0].Color);
            Assert.Equal(1.0, brush.GradientStops[1].Offset, 6);
            Assert.Equal(Color.FromArgb(64, 255, 255, 255), brush.GradientStops[1].Color);
        });
    }

    [Fact]
    public void CreateFrozenWipeBrush_InvalidOrNarrowEdge_ReturnsNull()
    {
        RunOnStaThread(() =>
        {
            Assert.Null(LyricWipeBrushHelper.CreateFrozenWipeBrush(double.NaN, 10.0, 1.0, 0.3));
            Assert.Null(LyricWipeBrushHelper.CreateFrozenWipeBrush(0.0, double.PositiveInfinity, 1.0, 0.3));
            Assert.Null(LyricWipeBrushHelper.CreateFrozenWipeBrush(0.0, 10.0, double.NaN, 0.3));
            Assert.Null(LyricWipeBrushHelper.CreateFrozenWipeBrush(0.0, 10.0, 1.0, double.NegativeInfinity));
            Assert.Null(LyricWipeBrushHelper.CreateFrozenWipeBrush(10.0, 10.49, 1.0, 0.3));
        });
    }

    [Fact]
    public void GetFrozenWhiteAlphaBrush_Covers256EntriesAndReusesFrozenInstances()
    {
        RunOnStaThread(() =>
        {
            for (int i = 0; i <= 255; i++)
            {
                double opacity = i / 255.0;
                var b1 = LyricGlyphRunHelper.GetFrozenWhiteAlphaBrush(opacity);
                var b2 = LyricGlyphRunHelper.GetFrozenWhiteAlphaBrush(opacity);
                Assert.True(b1.IsFrozen);
                Assert.Equal(Color.FromArgb((byte)i, 255, 255, 255), b1.Color);
                Assert.Same(b1, b2);
            }

            Assert.Equal((byte)0, LyricGlyphRunHelper.GetFrozenWhiteAlphaBrush(-0.5).Color.A);
            Assert.Equal((byte)255, LyricGlyphRunHelper.GetFrozenWhiteAlphaBrush(1.5).Color.A);
        });
    }

    [Fact]
    public void Extract_VietnameseDiacritics_ReturnsGlyphRunsAndDropsFormattedText()
    {
        RunOnStaThread(() =>
        {
            var ft = CreateFormattedText("Người ơi đừng khóc", Brushes.White);
            var visual = LyricGlyphRunHelper.Extract(ft);

            Assert.NotNull(visual.GlyphRuns);
            Assert.NotEmpty(visual.GlyphRuns!);
            Assert.Null(visual.FallbackText);
        });
    }

    [Fact]
    public void Extract_NonDefaultForegroundBrush_FallsBackToFormattedText()
    {
        RunOnStaThread(() =>
        {
            var ft = CreateFormattedText("Hello", Brushes.Red);
            var visual = LyricGlyphRunHelper.Extract(ft);

            Assert.Null(visual.GlyphRuns);
            Assert.Same(ft, visual.FallbackText);
        });
    }

    [Fact]
    public void TryExtractPlainGlyphRuns_RejectsGeometryAndNonIdentityTransform()
    {
        RunOnStaThread(() =>
        {
            var geomGroup = new DrawingGroup();
            geomGroup.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, 5, 5))));
            Assert.False(LyricGlyphRunHelper.TryExtractPlainGlyphRuns(geomGroup, out var geomRuns));
            Assert.Null(geomRuns);

            var transformedGroup = new DrawingGroup { Transform = new TranslateTransform(2, 3) };
            var ft = CreateFormattedText("Test", Brushes.White);
            var temp = new DrawingGroup();
            using (var dc = temp.Open())
                dc.DrawText(ft, new Point(0, 0));
            transformedGroup.Children.Add(temp);

            Assert.False(LyricGlyphRunHelper.TryExtractPlainGlyphRuns(transformedGroup, out var txRuns));
            Assert.Null(txRuns);
        });
    }

    [Fact]
    public void DrawTokenAndDrawWipingToken_MultipleTokens_UseDistinctTransformsAndZeroOpacityMasks()
    {
        RunOnStaThread(() =>
        {
            var vis1 = LyricGlyphRunHelper.Extract(CreateFormattedText("Xin", Brushes.White));
            var vis2 = LyricGlyphRunHelper.Extract(CreateFormattedText("chào", Brushes.White));

            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                LyricGlyphRunHelper.DrawToken(dc, vis1, 10.0, 4.0, 0.9);
                LyricGlyphRunHelper.DrawWipingToken(dc, vis2, 45.0, 18.0, 2.0, 14.0, 1.0, 0.35, 0.7);
            }

            Assert.NotNull(dv.Drawing);
            var offsets = new List<Point>();
            bool sawGradientGlyphRun = false;
            bool sawOpacityMask = false;

            Walk(dv.Drawing, Matrix.Identity, ref sawGradientGlyphRun, ref sawOpacityMask, offsets);

            Assert.False(sawOpacityMask);
            Assert.True(sawGradientGlyphRun);
            Assert.Contains(offsets, p => Math.Abs(p.X - 10.0) < 0.01 && Math.Abs(p.Y - 4.0) < 0.01);
            Assert.Contains(offsets, p => Math.Abs(p.X - 45.0) < 0.01 && Math.Abs(p.Y - 18.0) < 0.01);
        });
    }

    private static void Walk(
        Drawing drawing,
        Matrix currentMatrix,
        ref bool sawGradientGlyphRun,
        ref bool sawOpacityMask,
        List<Point> glyphOffsets)
    {
        if (drawing is DrawingGroup g)
        {
            if (g.OpacityMask is not null)
                sawOpacityMask = true;

            Matrix next = currentMatrix;
            if (g.Transform is not null)
                next = Matrix.Multiply(g.Transform.Value, currentMatrix);

            foreach (var child in g.Children)
                Walk(child, next, ref sawGradientGlyphRun, ref sawOpacityMask, glyphOffsets);
        }
        else if (drawing is GlyphRunDrawing grd)
        {
            glyphOffsets.Add(new Point(currentMatrix.OffsetX, currentMatrix.OffsetY));
            if (grd.ForegroundBrush is LinearGradientBrush)
                sawGradientGlyphRun = true;
        }
    }

    private static FormattedText CreateFormattedText(string text, Brush brush) =>
        new(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
            13.5,
            brush,
            1.0);

    private static void RunOnStaThread(Action action)
    {
        ExceptionDispatchInfo? captured = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                captured = ExceptionDispatchInfo.Capture(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        captured?.Throw();
    }
}
