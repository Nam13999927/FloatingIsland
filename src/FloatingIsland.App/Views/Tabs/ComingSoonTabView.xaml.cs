using System.Windows.Controls;

namespace FloatingIsland.App.Views.Tabs;

public partial class ComingSoonTabView : UserControl
{
    public ComingSoonTabView(string title, string description)
    {
        InitializeComponent();
        TitleBlock.Text = title;
        DescBlock.Text = description;
    }
}
