using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace FloatingIsland.App.Controls;

/// <summary>
/// Apple-style flat dark 5-step discrete weight slider with a tapered wedge track
/// (thin left to thick right) and thin/bold 'A' endpoints.
/// </summary>
public sealed class TaperedWeightSlider : Slider
{
    private const string TemplateXaml =
        """
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                         TargetType="Slider">
            <Grid x:Name="Root" VerticalAlignment="Center" Background="Transparent">
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="Auto" />
                    <ColumnDefinition Width="*" />
                    <ColumnDefinition Width="Auto" />
                </Grid.ColumnDefinitions>

                <TextBlock Grid.Column="0"
                           Text="A"
                           FontSize="12"
                           FontWeight="Light"
                           Foreground="{DynamicResource TextSecondaryBrush}"
                           FontFamily="{DynamicResource AppFontFamily}"
                           VerticalAlignment="Center"
                           Margin="0,0,12,0"
                           IsHitTestVisible="False" />

                <Grid Grid.Column="1" Height="26" VerticalAlignment="Center" Background="Transparent">
                    <Grid x:Name="PART_WedgeHost" Margin="9,0,9,0" IsHitTestVisible="False" />
                    <Track x:Name="PART_Track" VerticalAlignment="Center">
                        <Track.DecreaseRepeatButton>
                            <RepeatButton Command="Slider.DecreaseLarge" Focusable="False" IsTabStop="False">
                                <RepeatButton.Template>
                                    <ControlTemplate TargetType="RepeatButton">
                                        <Border Height="24" Background="Transparent" />
                                    </ControlTemplate>
                                </RepeatButton.Template>
                            </RepeatButton>
                        </Track.DecreaseRepeatButton>
                        <Track.IncreaseRepeatButton>
                            <RepeatButton Command="Slider.IncreaseLarge" Focusable="False" IsTabStop="False">
                                <RepeatButton.Template>
                                    <ControlTemplate TargetType="RepeatButton">
                                        <Border Height="24" Background="Transparent" />
                                    </ControlTemplate>
                                </RepeatButton.Template>
                            </RepeatButton>
                        </Track.IncreaseRepeatButton>
                        <Track.Thumb>
                            <Thumb Width="18" Height="18">
                                <Thumb.Template>
                                    <ControlTemplate TargetType="Thumb">
                                        <Ellipse x:Name="ThumbCircle"
                                                 Fill="{DynamicResource ToggleThumbBrush}"
                                                 Stroke="#FF262630"
                                                 StrokeThickness="1.5" />
                                        <ControlTemplate.Triggers>
                                            <Trigger Property="IsMouseOver" Value="True">
                                                <Setter TargetName="ThumbCircle" Property="Stroke" Value="{DynamicResource AccentPrimaryBrush}" />
                                            </Trigger>
                                            <Trigger Property="IsDragging" Value="True">
                                                <Setter TargetName="ThumbCircle" Property="Stroke" Value="{DynamicResource AccentPrimaryBrush}" />
                                                <Setter TargetName="ThumbCircle" Property="StrokeThickness" Value="2" />
                                            </Trigger>
                                        </ControlTemplate.Triggers>
                                    </ControlTemplate>
                                </Thumb.Template>
                            </Thumb>
                        </Track.Thumb>
                    </Track>
                </Grid>

                <TextBlock Grid.Column="2"
                           Text="A"
                           FontSize="14"
                           FontWeight="Bold"
                           Foreground="{DynamicResource TextPrimaryBrush}"
                           FontFamily="{DynamicResource AppFontFamily}"
                           VerticalAlignment="Center"
                           Margin="12,0,0,0"
                           IsHitTestVisible="False" />
            </Grid>
            <ControlTemplate.Triggers>
                <Trigger Property="IsEnabled" Value="False">
                    <Setter TargetName="Root" Property="Opacity" Value="0.38" />
                    <Setter Property="Cursor" Value="Arrow" />
                </Trigger>
            </ControlTemplate.Triggers>
        </ControlTemplate>
        """;

    private static readonly ControlTemplate CachedTemplate = (ControlTemplate)XamlReader.Parse(TemplateXaml);

    public TaperedWeightSlider()
    {
        Minimum = 1;
        Maximum = 5;
        SmallChange = 1;
        LargeChange = 1;
        TickFrequency = 1;
        IsSnapToTickEnabled = true;
        IsMoveToPointEnabled = true;
        Height = 32;
        Cursor = Cursors.Hand;
        Focusable = true;
        VerticalAlignment = VerticalAlignment.Center;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        Template = CachedTemplate;

        SetCurrentValue(AutomationProperties.NameProperty, "Độ đậm chữ đồng hồ");
        SetResourceReference(FocusVisualStyleProperty, "PillFocusVisualStyle");
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (GetTemplateChild("PART_WedgeHost") is Grid host)
        {
            host.Children.Clear();
            var wedge = new TaperedWedgeTrack();
            wedge.SetBinding(TaperedWedgeTrack.ValueProperty, new Binding(nameof(Value)) { Source = this });
            wedge.SetBinding(TaperedWedgeTrack.MinimumProperty, new Binding(nameof(Minimum)) { Source = this });
            wedge.SetBinding(TaperedWedgeTrack.MaximumProperty, new Binding(nameof(Maximum)) { Source = this });
            host.Children.Add(wedge);
        }
    }

    private static Brush CreateFrozenBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private sealed class TaperedWedgeTrack : FrameworkElement
    {
        public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
            nameof(Value),
            typeof(double),
            typeof(TaperedWedgeTrack),
            new FrameworkPropertyMetadata(3.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(
            nameof(Minimum),
            typeof(double),
            typeof(TaperedWedgeTrack),
            new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
            nameof(Maximum),
            typeof(double),
            typeof(TaperedWedgeTrack),
            new FrameworkPropertyMetadata(5.0, FrameworkPropertyMetadataOptions.AffectsRender));

        private static readonly Brush TrackBrush = CreateFrozenBrush(0xFF, 0x30, 0x30, 0x3B);
        private static readonly Brush ActiveFillBrush = CreateFrozenBrush(0xFF, 0x62, 0x6A, 0x80);
        private static readonly Brush TickBrush = CreateFrozenBrush(0x45, 0xFF, 0xFF, 0xFF);

        public double Value
        {
            get => (double)GetValue(ValueProperty);
            set => SetValue(ValueProperty, value);
        }

        public double Minimum
        {
            get => (double)GetValue(MinimumProperty);
            set => SetValue(MinimumProperty, value);
        }

        public double Maximum
        {
            get => (double)GetValue(MaximumProperty);
            set => SetValue(MaximumProperty, value);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double width = ActualWidth;
            double height = ActualHeight;
            if (width <= 6.0 || height <= 4.0)
                return;

            double cy = height * 0.5;
            const double leftR = 1.6;
            const double rightR = 5.4;

            var wedge = new StreamGeometry();
            using (var ctx = wedge.Open())
            {
                ctx.BeginFigure(new Point(leftR, cy - leftR), isFilled: true, isClosed: true);
                ctx.LineTo(new Point(width - rightR, cy - rightR), isStroked: false, isSmoothJoin: true);
                ctx.ArcTo(new Point(width - rightR, cy + rightR), new Size(rightR, rightR), 0, isLargeArc: false, SweepDirection.Clockwise, isStroked: false, isSmoothJoin: true);
                ctx.LineTo(new Point(leftR, cy + leftR), isStroked: false, isSmoothJoin: true);
                ctx.ArcTo(new Point(leftR, cy - leftR), new Size(leftR, leftR), 0, isLargeArc: false, SweepDirection.Clockwise, isStroked: false, isSmoothJoin: true);
            }
            wedge.Freeze();

            dc.DrawGeometry(TrackBrush, null, wedge);

            double span = Math.Max(0.0001, Maximum - Minimum);
            double progress = Math.Clamp((Value - Minimum) / span, 0.0, 1.0);
            if (progress > 0.001)
            {
                var clip = new RectangleGeometry(new Rect(0, 0, Math.Max(leftR * 2.0, width * progress), height));
                clip.Freeze();
                dc.PushClip(wedge);
                dc.DrawGeometry(ActiveFillBrush, null, clip);
                dc.Pop();
            }

            // 5 subtle discrete step dots aligned along the tapered wedge.
            for (int i = 0; i < 5; i++)
            {
                double t = i / 4.0;
                double x = t * width;
                dc.DrawEllipse(TickBrush, null, new Point(x, cy), 1.15, 1.15);
            }
        }
    }
}
