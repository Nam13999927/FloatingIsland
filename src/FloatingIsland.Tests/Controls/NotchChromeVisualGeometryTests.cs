using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Media;
using FloatingIsland.App.Controls;
using FloatingIsland.Core.Config;

namespace FloatingIsland.Tests.Controls;

public sealed class NotchChromeVisualGeometryTests
{
    private sealed class CountingGrid : System.Windows.Controls.Grid
    {
        public int MeasureCount { get; private set; }
        public int ArrangeCount { get; private set; }

        protected override Size MeasureOverride(Size constraint)
        {
            MeasureCount++;
            return base.MeasureOverride(constraint);
        }

        protected override Size ArrangeOverride(Size arrangeSize)
        {
            ArrangeCount++;
            return base.ArrangeOverride(arrangeSize);
        }
    }

    [Fact]
    public void VisualWidthHeight_Change_DoesNotInvalidateMeasureOrArrange()
    {
        RunOnStaThread(() =>
        {
            var parent = new CountingGrid { Width = 700, Height = 460 };
            var chrome = new NotchChrome
            {
                Width = 700,
                Height = 460,
                Shape = IslandShape.Pill,
                CornerRadius = 18,
                VisualWidth = 132,
                VisualHeight = 36,
                Fill = Brushes.Black
            };
            parent.Children.Add(chrome);
            parent.Measure(new Size(700, 460));
            parent.Arrange(new Rect(0, 0, 700, 460));
            parent.UpdateLayout();

            int measureBefore = parent.MeasureCount;
            int arrangeBefore = parent.ArrangeCount;

            chrome.VisualWidth = 200;
            chrome.VisualHeight = 40;
            parent.UpdateLayout();

            Assert.True(chrome.IsMeasureValid);
            Assert.Equal(measureBefore, parent.MeasureCount);
            Assert.Equal(arrangeBefore, parent.ArrangeCount);
            Assert.Equal(new Rect(250, 0, 200, 40), chrome.GetRenderedBounds());
        });
    }

    [Fact]
    public void HitTestCore_ReturnsNullOutsideVisualBounds_AndHitsInside_BothPillAndNotch()
    {
        RunOnStaThread(() =>
        {
            var pill = new NotchChrome
            {
                Width = 700,
                Height = 460,
                Shape = IslandShape.Pill,
                CornerRadius = 18,
                VisualWidth = 140,
                VisualHeight = 36,
                Fill = Brushes.Black,
                IsHitTestVisible = true
            };
            pill.Measure(new Size(700, 460));
            pill.Arrange(new Rect(0, 0, 700, 460));

            // Outside visual shell (transparent area on 700px canvas) -> must NOT swallow clicks
            Assert.Null(VisualTreeHelper.HitTest(pill, new Point(10, 10)));
            Assert.Null(VisualTreeHelper.HitTest(pill, new Point(690, 10)));
            Assert.Null(VisualTreeHelper.HitTest(pill, new Point(350, 60)));
            // Rounded corner cutout outside arc (left edge at x=280, y=0..36, corner=18 -> (281,1) is outside)
            Assert.Null(VisualTreeHelper.HitTest(pill, new Point(281, 1)));
            // Center of rendered pill -> hit!
            Assert.NotNull(VisualTreeHelper.HitTest(pill, new Point(350, 18)));

            var notch = new NotchChrome
            {
                Width = 700,
                Height = 460,
                Shape = IslandShape.Notch,
                CornerRadius = 18,
                EarRadius = 10,
                VisualWidth = 160,
                VisualHeight = 36,
                Fill = Brushes.Black,
                IsHitTestVisible = true
            };
            notch.Measure(new Size(700, 460));
            notch.Arrange(new Rect(0, 0, 700, 460));

            Assert.Null(VisualTreeHelper.HitTest(notch, new Point(50, 10)));
            Assert.Null(VisualTreeHelper.HitTest(notch, new Point(350, 80)));
            Assert.NotNull(VisualTreeHelper.HitTest(notch, new Point(350, 18)));
        });
    }

    [Fact]
    public void UpdatePillClipGeometry_MutatesInPlaceCentered()
    {
        RunOnStaThread(() =>
        {
            var reusable = new RectangleGeometry();
            NotchChrome.UpdatePillClipGeometry(reusable, canvasWidth: 700, visualWidth: 200, visualHeight: 40, cornerRadius: 20);
            Assert.Equal(new Rect(250, 0, 200, 40), reusable.Rect);
            Assert.Equal(20.0, reusable.RadiusX, 2);
            Assert.Equal(20.0, reusable.RadiusY, 2);

            NotchChrome.UpdatePillClipGeometry(reusable, canvasWidth: 700, visualWidth: 620, visualHeight: 300, cornerRadius: 28);
            Assert.Equal(new Rect(40, 0, 620, 300), reusable.Rect);
            Assert.Equal(28.0, reusable.RadiusX, 2);
            Assert.Equal(28.0, reusable.RadiusY, 2);
        });
    }

    private static void RunOnStaThread(Action action)
    {
        Exception? captured = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { captured = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (captured is not null)
            ExceptionDispatchInfo.Capture(captured).Throw();
    }
}
