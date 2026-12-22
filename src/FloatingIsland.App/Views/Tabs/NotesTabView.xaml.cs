using System.Windows;
using System.Windows.Controls;
using FloatingIsland.App.ViewModels;
using FloatingIsland.Core.LocalSend;

namespace FloatingIsland.App.Views.Tabs;

public partial class NotesTabView : UserControl
{
    public event Action<bool>? PopupMenuStateChanged;

    public NotesTabView()
    {
        InitializeComponent();
    }

    private async void SendNoteButton_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not NotesTabViewModel vm || sender is not Button btn)
            return;

        if (vm.Peers.Count == 1)
        {
            await vm.SendNoteToPeerAsync(vm.Peers[0]);
            return;
        }

        if (vm.Peers.Count == 0)
        {
            vm.SaveStatusText = "Chưa thấy thiết bị LAN";
            return;
        }

        var menu = new ContextMenu();
        menu.Opened += (_, _) => PopupMenuStateChanged?.Invoke(true);
        menu.Closed += (_, _) => PopupMenuStateChanged?.Invoke(false);
        foreach (var peer in vm.Peers)
        {
            var mi = new MenuItem { Header = $"Gửi tới {peer.Alias} ({peer.IpAddress})", Tag = peer };
            mi.Click += async (_, _) =>
            {
                if (mi.Tag is LocalSendPeer selected)
                    await vm.SendNoteToPeerAsync(selected);
            };
            menu.Items.Add(mi);
        }
        menu.PlacementTarget = btn;
        menu.IsOpen = true;
    }
}
