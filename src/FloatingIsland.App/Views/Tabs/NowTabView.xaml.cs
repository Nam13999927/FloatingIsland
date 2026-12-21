using System.Windows.Controls;
using System.Windows.Input;
using FloatingIsland.App.ViewModels;

namespace FloatingIsland.App.Views.Tabs;

public partial class NowTabView : UserControl
{
    public NowTabView()
    {
        InitializeComponent();
    }

    private void MediaHeader_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is NowTabViewModel vm)
            vm.FocusMediaAppCommand.Execute(null);
    }
}
