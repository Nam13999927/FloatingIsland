using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using FloatingIsland.App.Services;
using FloatingIsland.Core.Config;
using FloatingIsland.Platform.Windowing;

namespace FloatingIsland.App.Views;

public enum AnnotationTool
{
    Pen,
    Rectangle,
    Arrow,
    MosaicBlur
}

public partial class AnnotationWindow : Window
{
    private const int MosaicBlockSize = 12;

    private static readonly Color[] PaletteColors =
    {
        Color.FromRgb(0xEF, 0x44, 0x44), // Red
        Color.FromRgb(0xF5, 0x9E, 0x0B), // Amber
        Color.FromRgb(0x22, 0xC5, 0x5E), // Green
        Color.FromRgb(0x4F, 0x7C, 0xFF), // Blue
        Color.FromRgb(0xF4, 0xF4, 0xF7)  // White
    };

    private static readonly double[] StrokeSizes = { 2.0, 4.0, 7.0 };

    private sealed record AnnotationOp(
        AnnotationTool Tool,
        Color Color,
        double Thickness,
        List<Point> Points);

    private readonly BitmapSource _originalImage;
    private readonly AppSettings _settings;
    private readonly Action<string>? _sendViaLocalSend;
    private readonly Action<BitmapSource>? _onCopied;
    private readonly Action<string>? _onSaved;
    private readonly List<AnnotationOp> _ops = new();
    private readonly Stack<AnnotationOp> _redoStack = new();

    private AnnotationTool _activeTool = AnnotationTool.Pen;
    private Color _activeColor = PaletteColors[0];
    private double _activeThickness = StrokeSizes[1];
    private AnnotationOp? _inProgressOp;
    private BitmapSource _renderedBitmap;

    public AnnotationWindow(
        BitmapSource baseImage,
        AppSettings settings,
        Action<string>? sendViaLocalSend = null,
        Action<BitmapSource>? onCopied = null,
        Action<string>? onSaved = null)
    {
        _originalImage = baseImage;
        _renderedBitmap = baseImage;
        _settings = settings;
        _sendViaLocalSend = sendViaLocalSend;
        _onCopied = onCopied;
        _onSaved = onSaved;

        InitializeComponent();
        BuildColorPalette();
        BuildThicknessButtons();
        RenderComposite();
        UpdateUndoRedoState();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowActivationHelper.ApplyDarkTitleBar(new WindowInteropHelper(this).Handle);
    }

    private void BuildColorPalette()
    {
        ColorPalettePanel.Children.Clear();
        foreach (var color in PaletteColors)
        {
            var c = color;
            var btn = new Button
            {
                Width = 24,
                Height = 24,
                Margin = new Thickness(0, 0, 4, 0),
                Cursor = Cursors.Hand,
                Tag = c
            };
            btn.Click += (_, _) =>
            {
                _activeColor = c;
                RefreshColorPaletteSelection();
            };

            var bd = new Border
            {
                Width = 20,
                Height = 20,
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(c),
                BorderThickness = new Thickness(2),
                BorderBrush = c == _activeColor ? Brushes.White : Brushes.Transparent
            };
            btn.Template = CreateSimpleButtonTemplate();
            btn.Content = bd;
            ColorPalettePanel.Children.Add(btn);
        }
    }

    private void RefreshColorPaletteSelection()
    {
        foreach (Button btn in ColorPalettePanel.Children)
        {
            if (btn.Content is Border bd && btn.Tag is Color c)
                bd.BorderBrush = c == _activeColor ? Brushes.White : new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));
        }
    }

    private void BuildThicknessButtons()
    {
        ThicknessPanel.Children.Clear();
        foreach (var size in StrokeSizes)
        {
            var s = size;
            var btn = new Button
            {
                Width = 28,
                Height = 28,
                Margin = new Thickness(0, 0, 4, 0),
                Cursor = Cursors.Hand,
                Tag = s,
                ToolTip = $"Độ dày {s:0}px",
                Template = CreateSimpleButtonTemplate()
            };
            btn.Click += (_, _) =>
            {
                _activeThickness = s;
                RefreshThicknessSelection();
            };

            var dotSize = s + 4;
            var bd = new Border
            {
                Width = 28,
                Height = 28,
                CornerRadius = new CornerRadius(14),
                Background = Math.Abs(s - _activeThickness) < 0.1
                    ? (Brush)FindResource("NavActiveBgBrush")
                    : Brushes.Transparent,
                Child = new Ellipse
                {
                    Width = dotSize,
                    Height = dotSize,
                    Fill = (Brush)FindResource("TextPrimaryBrush"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            btn.Content = bd;
            ThicknessPanel.Children.Add(btn);
        }
    }

    private void RefreshThicknessSelection()
    {
        foreach (Button btn in ThicknessPanel.Children)
        {
            if (btn.Content is Border bd && btn.Tag is double s)
            {
                bd.Background = Math.Abs(s - _activeThickness) < 0.1
                    ? (Brush)FindResource("NavActiveBgBrush")
                    : Brushes.Transparent;
            }
        }
    }

    private static ControlTemplate CreateSimpleButtonTemplate()
    {
        var template = new ControlTemplate(typeof(Button));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        template.VisualTree = presenter;
        return template;
    }

    private void Tool_Changed(object sender, RoutedEventArgs e)
    {
        if (ToolPen?.IsChecked == true) _activeTool = AnnotationTool.Pen;
        else if (ToolRect?.IsChecked == true) _activeTool = AnnotationTool.Rectangle;
        else if (ToolArrow?.IsChecked == true) _activeTool = AnnotationTool.Arrow;
        else if (ToolBlur?.IsChecked == true) _activeTool = AnnotationTool.MosaicBlur;
    }

    private void CanvasHost_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var pt = ClampPoint(e.GetPosition(CanvasHost));
        _inProgressOp = new AnnotationOp(_activeTool, _activeColor, _activeThickness, new List<Point> { pt });
        CanvasHost.CaptureMouse();
        DrawLivePreview();
    }

    private void CanvasHost_MouseMove(object sender, MouseEventArgs e)
    {
        if (_inProgressOp is null)
            return;

        var pt = ClampPoint(e.GetPosition(CanvasHost));
        if (_inProgressOp.Tool == AnnotationTool.Pen)
        {
            _inProgressOp.Points.Add(pt);
        }
        else
        {
            if (_inProgressOp.Points.Count == 1)
                _inProgressOp.Points.Add(pt);
            else
                _inProgressOp.Points[1] = pt;
        }
        DrawLivePreview();
    }

    private void CanvasHost_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_inProgressOp is null)
            return;

        CanvasHost.ReleaseMouseCapture();
        LivePreviewCanvas.Children.Clear();

        var op = _inProgressOp;
        _inProgressOp = null;

        if (op.Points.Count >= 2 || (op.Tool == AnnotationTool.Pen && op.Points.Count >= 1))
        {
            _ops.Add(op);
            _redoStack.Clear();
            RenderComposite();
            UpdateUndoRedoState();
        }
    }

    private void DrawLivePreview()
    {
        LivePreviewCanvas.Children.Clear();
        if (_inProgressOp is null || _inProgressOp.Points.Count == 0)
            return;

        var op = _inProgressOp;
        var brush = new SolidColorBrush(op.Color);
        if (op.Tool == AnnotationTool.Pen)
        {
            var poly = new Polyline
            {
                Stroke = brush,
                StrokeThickness = op.Thickness,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Points = new PointCollection(op.Points)
            };
            LivePreviewCanvas.Children.Add(poly);
        }
        else if (op.Points.Count >= 2)
        {
            var p1 = op.Points[0];
            var p2 = op.Points[1];
            if (op.Tool is AnnotationTool.Rectangle or AnnotationTool.MosaicBlur)
            {
                var rect = new Rectangle
                {
                    Width = Math.Abs(p2.X - p1.X),
                    Height = Math.Abs(p2.Y - p1.Y),
                    Stroke = op.Tool == AnnotationTool.MosaicBlur ? Brushes.White : brush,
                    StrokeThickness = op.Tool == AnnotationTool.MosaicBlur ? 1.5 : op.Thickness,
                    StrokeDashArray = op.Tool == AnnotationTool.MosaicBlur ? new DoubleCollection { 4, 3 } : null,
                    Fill = op.Tool == AnnotationTool.MosaicBlur ? new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)) : Brushes.Transparent
                };
                Canvas.SetLeft(rect, Math.Min(p1.X, p2.X));
                Canvas.SetTop(rect, Math.Min(p1.Y, p2.Y));
                LivePreviewCanvas.Children.Add(rect);
            }
            else if (op.Tool == AnnotationTool.Arrow)
            {
                var line = new Line
                {
                    X1 = p1.X, Y1 = p1.Y, X2 = p2.X, Y2 = p2.Y,
                    Stroke = brush, StrokeThickness = op.Thickness,
                    StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
                };
                LivePreviewCanvas.Children.Add(line);
                var arrowHead = CreateArrowHeadGeometry(p1, p2, op.Thickness);
                LivePreviewCanvas.Children.Add(new System.Windows.Shapes.Path { Data = arrowHead, Fill = brush });
            }
        }
    }

    private void RenderComposite()
    {
        int w = _originalImage.PixelWidth;
        int h = _originalImage.PixelHeight;
        if (w <= 0 || h <= 0)
            return;

        // Apply permanent mosaic blurs directly onto BGRA pixel buffer first
        BitmapSource currentBase = _originalImage;
        var blurOps = _ops.Where(o => o.Tool == AnnotationTool.MosaicBlur && o.Points.Count >= 2).ToList();
        if (blurOps.Count > 0)
        {
            var converted = new FormatConvertedBitmap(_originalImage, PixelFormats.Bgra32, null, 0);
            int stride = w * 4;
            byte[] pixels = new byte[stride * h];
            converted.CopyPixels(pixels, stride, 0);

            foreach (var blur in blurOps)
            {
                int x1 = Math.Clamp((int)Math.Floor(Math.Min(blur.Points[0].X, blur.Points[1].X)), 0, w);
                int y1 = Math.Clamp((int)Math.Floor(Math.Min(blur.Points[0].Y, blur.Points[1].Y)), 0, h);
                int x2 = Math.Clamp((int)Math.Ceiling(Math.Max(blur.Points[0].X, blur.Points[1].X)), 0, w);
                int y2 = Math.Clamp((int)Math.Ceiling(Math.Max(blur.Points[0].Y, blur.Points[1].Y)), 0, h);
                ApplyMosaic(pixels, w, h, stride, x1, y1, x2, y2, MosaicBlockSize);
            }

            var blurred = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
            blurred.Freeze();
            currentBase = blurred;
        }

        // Composite vector annotations onto base image
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawImage(currentBase, new Rect(0, 0, w, h));
            foreach (var op in _ops)
            {
                if (op.Tool == AnnotationTool.MosaicBlur)
                    continue;

                var brush = new SolidColorBrush(op.Color);
                brush.Freeze();
                var pen = new Pen(brush, op.Thickness)
                {
                    StartLineCap = PenLineCap.Round,
                    EndLineCap = PenLineCap.Round,
                    LineJoin = PenLineJoin.Round
                };
                pen.Freeze();

                switch (op.Tool)
                {
                    case AnnotationTool.Pen when op.Points.Count == 1:
                        dc.DrawEllipse(brush, null, op.Points[0], op.Thickness / 2.0, op.Thickness / 2.0);
                        break;
                    case AnnotationTool.Pen when op.Points.Count >= 2:
                        var geo = new StreamGeometry();
                        using (var ctx = geo.Open())
                        {
                            ctx.BeginFigure(op.Points[0], false, false);
                            ctx.PolyLineTo(op.Points.Skip(1).ToList(), true, true);
                        }
                        geo.Freeze();
                        dc.DrawGeometry(null, pen, geo);
                        break;
                    case AnnotationTool.Rectangle when op.Points.Count >= 2:
                        dc.DrawRectangle(null, pen, new Rect(op.Points[0], op.Points[1]));
                        break;
                    case AnnotationTool.Arrow when op.Points.Count >= 2:
                        dc.DrawLine(pen, op.Points[0], op.Points[1]);
                        dc.DrawGeometry(brush, null, CreateArrowHeadGeometry(op.Points[0], op.Points[1], op.Thickness));
                        break;
                }
            }
        }

        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        _renderedBitmap = rtb;
        PreviewImage.Source = rtb;
        CanvasHost.Width = w;
        CanvasHost.Height = h;
    }

    private static void ApplyMosaic(byte[] pixels, int imgW, int imgH, int stride, int x1, int y1, int x2, int y2, int block)
    {
        for (int by = y1; by < y2; by += block)
        {
            int byEnd = Math.Min(by + block, y2);
            for (int bx = x1; bx < x2; bx += block)
            {
                int bxEnd = Math.Min(bx + block, x2);
                long sumB = 0, sumG = 0, sumR = 0, sumA = 0, count = 0;

                for (int y = by; y < byEnd; y++)
                {
                    int row = y * stride;
                    for (int x = bx; x < bxEnd; x++)
                    {
                        int i = row + x * 4;
                        sumB += pixels[i];
                        sumG += pixels[i + 1];
                        sumR += pixels[i + 2];
                        sumA += pixels[i + 3];
                        count++;
                    }
                }

                if (count == 0) continue;
                byte b = (byte)(sumB / count);
                byte g = (byte)(sumG / count);
                byte r = (byte)(sumR / count);
                byte a = (byte)(sumA / count);

                for (int y = by; y < byEnd; y++)
                {
                    int row = y * stride;
                    for (int x = bx; x < bxEnd; x++)
                    {
                        int i = row + x * 4;
                        pixels[i] = b;
                        pixels[i + 1] = g;
                        pixels[i + 2] = r;
                        pixels[i + 3] = a;
                    }
                }
            }
        }
    }

    private static Geometry CreateArrowHeadGeometry(Point p1, Point p2, double thickness)
    {
        var vec = p2 - p1;
        if (vec.Length < 1)
            return Geometry.Empty;

        vec.Normalize();
        double headLen = 10 + thickness * 2.2;
        double headW = 6 + thickness * 1.4;
        var perp = new Vector(-vec.Y, vec.X);

        var left = p2 - vec * headLen + perp * headW;
        var right = p2 - vec * headLen - perp * headW;

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(p2, true, true);
            ctx.LineTo(left, true, false);
            ctx.LineTo(right, true, false);
        }
        geo.Freeze();
        return geo;
    }

    private Point ClampPoint(Point p) =>
        new(Math.Clamp(p.X, 0, _originalImage.PixelWidth), Math.Clamp(p.Y, 0, _originalImage.PixelHeight));

    private void Undo_Click(object sender, RoutedEventArgs e) => Undo();
    private void Redo_Click(object sender, RoutedEventArgs e) => Redo();

    private void Undo()
    {
        if (_ops.Count == 0) return;
        var last = _ops[^1];
        _ops.RemoveAt(_ops.Count - 1);
        _redoStack.Push(last);
        RenderComposite();
        UpdateUndoRedoState();
    }

    private void Redo()
    {
        if (_redoStack.Count == 0) return;
        _ops.Add(_redoStack.Pop());
        RenderComposite();
        UpdateUndoRedoState();
    }

    private void UpdateUndoRedoState()
    {
        BtnUndo.IsEnabled = _ops.Count > 0;
        BtnUndo.Opacity = _ops.Count > 0 ? 1.0 : 0.4;
        BtnRedo.IsEnabled = _redoStack.Count > 0;
        BtnRedo.Opacity = _redoStack.Count > 0 ? 1.0 : 0.4;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
        else if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control)
        {
            Undo();
            e.Handled = true;
        }
        else if (e.Key == Key.Y && Keyboard.Modifiers == ModifierKeys.Control)
        {
            Redo();
            e.Handled = true;
        }
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        CapturedImageHelper.CopyToClipboard(_renderedBitmap);
        _onCopied?.Invoke(_renderedBitmap);
        Close();
    }

    private void SavePng_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = CapturedImageHelper.SavePng(_renderedBitmap, _settings.CaptureSaveDir, "Annotated");
            _onSaved?.Invoke(path);
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Không thể lưu ảnh PNG: {ex.Message}", "Lỗi lưu ảnh", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void SendLocalSend_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var tempPath = CapturedImageHelper.SaveTempPngForLocalSend(_renderedBitmap, "Annotated");
            _sendViaLocalSend?.Invoke(tempPath);
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Không thể xuất ảnh để gửi LocalSend: {ex.Message}", "Lỗi gửi LocalSend", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
