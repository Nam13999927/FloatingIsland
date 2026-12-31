using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FloatingIsland.App.ViewModels;
using FloatingIsland.Core.LocalSend;
using FloatingIsland.Core.Notch;

namespace FloatingIsland.App.Views;

public partial class NotchWindow
{
    private Border CreateDropTile(string label, string iconResourceKey, string strokeResourceKey, object? tag, DragEventHandler dropHandler)
    {
        var border = new Border
        {
            Width = 138,
            Height = 102,
            Margin = new Thickness(4),
            BorderBrush = (Brush)FindResource("DashedBorderBrush"),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(12),
            AllowDrop = true,
            Tag = tag
        };
        border.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        border.Drop += dropHandler;
        border.DragOver += DropTarget_DragOver;
        border.DragEnter += DropTile_DragEnter;
        border.DragLeave += DropTile_DragLeave;

        var grid = new Grid();
        var dashedRect = new System.Windows.Shapes.Rectangle
        {
            RadiusX = 12,
            RadiusY = 12,
            StrokeThickness = 1.5,
            StrokeDashArray = new DoubleCollection { 4, 3 },
            IsHitTestVisible = false
        };
        dashedRect.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new System.Windows.Data.Binding("BorderBrush") { Source = border });

        var stack = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(8)
        };
        var icon = new System.Windows.Shapes.Path
        {
            Data = (Geometry)FindResource(iconResourceKey),
            Style = (Style)FindResource("LucideIconPathStyle"),
            Width = 20,
            Height = 20,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, strokeResourceKey);
        var text = new TextBlock
        {
            Text = label,
            Style = (Style)FindResource("BaseTextStyle"),
            FontSize = 12,
            FontWeight = FontWeights.Medium,
            Margin = new Thickness(0, 8, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        stack.Children.Add(icon);
        stack.Children.Add(text);
        grid.Children.Add(dashedRect);
        grid.Children.Add(stack);
        border.Child = grid;
        return border;
    }

    private void DropTarget_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.UnicodeText))
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void DropTile_DragEnter(object sender, DragEventArgs e)
    {
        if (sender is Border bd)
        {
            bd.BorderBrush = (Brush)FindResource("DashedHoverBrush");
            bd.SetResourceReference(Border.BackgroundProperty, "CardHoverBgBrush");
        }
    }

    private void DropTile_DragLeave(object sender, DragEventArgs e)
    {
        if (sender is Border bd)
        {
            bd.BorderBrush = (Brush)FindResource("DashedBorderBrush");
            bd.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        }
    }

    private void DropToTray_Drop(object sender, DragEventArgs e)
    {
        if (sender is Border bd)
        {
            bd.BorderBrush = (Brush)FindResource("DashedBorderBrush");
            bd.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        }
        if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            _viewModel.LocalSendTab.AddPathsToTray(files);
            _viewModel.SelectTabCommand.Execute(NotchTabKind.FileTray);
        }
        _viewModel.IsDragOverDropZone = false;
        ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
        e.Handled = true;
    }

    private async void DropToLocalSendTile_Drop(object sender, DragEventArgs e)
    {
        try
        {
            e.Handled = true;
            if (sender is Border bd)
            {
                bd.BorderBrush = (Brush)FindResource("DashedBorderBrush");
                bd.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
            }
            _viewModel.IsDragOverDropZone = false;

            if (_viewModel.LocalSendTab.Peers.Count == 1)
            {
                var peer = _viewModel.LocalSendTab.Peers[0];
                _viewModel.SelectTabCommand.Execute(NotchTabKind.LocalSend);
                ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
                await SendDropDataToPeerAsync(peer, e);
            }
            else
            {
                _wasInsideWhilePinned = false;
                _viewModel.IsPinnedOpen = false;
                _viewModel.IsPointerInsideNotch = false;
                _pointerTracker.SuppressHoverUntilExit();
                if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files)
                {
                    _viewModel.LocalSendTab.AddPathsToTray(files);
                    _viewModel.ShowTransientToast("No LAN devices", "Saved to File Tray", "Check", TimeSpan.FromMilliseconds(2500));
                }
                else if (e.Data.GetDataPresent(DataFormats.UnicodeText))
                {
                    _viewModel.ShowTransientToast("No LAN devices", "Can't send text right now", "Copy", TimeSpan.FromMilliseconds(2500));
                }
                ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
            }
        }
        catch (Exception ex)
        {
            _viewModel.ShowTransientToast("Send failed", ex.Message, "Alert", TimeSpan.FromMilliseconds(2500));
        }
    }

    private async void DropToQr_Drop(object sender, DragEventArgs e)
    {
        try
        {
            e.Handled = true;
            if (sender is Border bd)
            {
                bd.BorderBrush = (Brush)FindResource("DashedBorderBrush");
                bd.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
            }
            _viewModel.IsDragOverDropZone = false;
            _wasInsideWhilePinned = false;
            _viewModel.IsPinnedOpen = false;
            _viewModel.IsPointerInsideNotch = false;
            _pointerTracker.SuppressHoverUntilExit();

            if (_viewModel.QrShare is not null)
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
                {
                    await _viewModel.QrShare.StartFilesAsync(files);
                }
                else if (e.Data.GetDataPresent(DataFormats.UnicodeText) && e.Data.GetData(DataFormats.UnicodeText) is string text && !string.IsNullOrWhiteSpace(text))
                {
                    await _viewModel.QrShare.StartTextOrUrlAsync(text);
                }
            }
            ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
        }
        catch (Exception ex)
        {
            _viewModel.ShowTransientToast("QR Share failed", ex.Message, "Alert", TimeSpan.FromMilliseconds(2500));
        }
    }

    private async void DropToPeer_Drop(object sender, DragEventArgs e)
    {
        try
        {
            e.Handled = true;
            if (sender is Border bd)
            {
                bd.BorderBrush = (Brush)FindResource("DashedBorderBrush");
                bd.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
            }
            _viewModel.IsDragOverDropZone = false;
            ApplyVisualState(_viewModel.EvaluateState(), snap: false);

            if (sender is FrameworkElement fe && fe.Tag is LocalSendPeer peer)
            {
                _viewModel.SelectTabCommand.Execute(NotchTabKind.LocalSend);
                ApplyVisualState(_viewModel.VisualState, snap: false, forceTargetUpdate: true);
                await SendDropDataToPeerAsync(peer, e);
            }
        }
        catch (Exception ex)
        {
            _viewModel.ShowTransientToast("Send failed", ex.Message, "Alert", TimeSpan.FromMilliseconds(2500));
        }
    }

    private async Task SendDropDataToPeerAsync(LocalSendPeer peer, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            await _viewModel.LocalSendTab.SendPathsInternalAsync(peer, files);
        }
        else if (e.Data.GetDataPresent(DataFormats.UnicodeText) && e.Data.GetData(DataFormats.UnicodeText) is string text)
        {
            _viewModel.LocalSendTab.TextToSend = text;
            await _viewModel.LocalSendTab.SendTextToPeerCommand.ExecuteAsync(peer);
        }
    }
}
