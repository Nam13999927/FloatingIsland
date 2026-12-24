using System.Windows;
using System.Windows.Media;

namespace FloatingIsland.App.Controls;

public static class MenuItemAssist
{
    public static readonly DependencyProperty IconDataProperty =
        DependencyProperty.RegisterAttached(
            "IconData",
            typeof(Geometry),
            typeof(MenuItemAssist),
            new PropertyMetadata(null));

    public static readonly DependencyProperty IsDestructiveProperty =
        DependencyProperty.RegisterAttached(
            "IsDestructive",
            typeof(bool),
            typeof(MenuItemAssist),
            new PropertyMetadata(false));

    public static readonly DependencyProperty HasBadgeDotProperty =
        DependencyProperty.RegisterAttached(
            "HasBadgeDot",
            typeof(bool),
            typeof(MenuItemAssist),
            new PropertyMetadata(false));

    public static Geometry? GetIconData(DependencyObject element) =>
        (Geometry?)element.GetValue(IconDataProperty);

    public static void SetIconData(DependencyObject element, Geometry? value) =>
        element.SetValue(IconDataProperty, value);

    public static bool GetIsDestructive(DependencyObject element) =>
        (bool)element.GetValue(IsDestructiveProperty);

    public static void SetIsDestructive(DependencyObject element, bool value) =>
        element.SetValue(IsDestructiveProperty, value);

    public static bool GetHasBadgeDot(DependencyObject element) =>
        (bool)element.GetValue(HasBadgeDotProperty);

    public static void SetHasBadgeDot(DependencyObject element, bool value) =>
        element.SetValue(HasBadgeDotProperty, value);
}
