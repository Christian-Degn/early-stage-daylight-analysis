using System.Windows;
using System.Windows.Controls;
using QuickDaylight.Core.Simplifier;
using QuickDaylight.Revit.Model;

namespace QuickDaylight.Revit.Ui;

internal static class GenericShadingWindow
{
    public static ContextSelection? Edit(Window owner, IReadOnlyList<string> types, ContextSelection selection)
    {
        var dialog = new Window
        {
            Title = "Generic model shading – Dagslys",
            Owner = owner,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 650,
            Height = 470,
            MinHeight = 300,
            ShowInTaskbar = false,
            Resources = Theme.Resources(),
        };
        var root = new DockPanel { Margin = new Thickness(18) };
        dialog.Content = root;
        var hint = Theme.Muted("Select the generic model types that cast shade. Types named like balconies are selected by default.");
        hint.Margin = new Thickness(0, 0, 0, 8);
        DockPanel.SetDock(hint, Dock.Top);
        root.Children.Add(hint);
        var search = new TextBox { Margin = new Thickness(0, 0, 0, 8), ToolTip = "Filter by family or type name" };
        var searchField = Theme.Field("Search", search, 64);
        DockPanel.SetDock(searchField, Dock.Top);
        root.Children.Add(searchField);

        var options = types.Select(type => (Name: type, Check: new CheckBox
        {
            Content = new TextBlock { Text = type, TextWrapping = TextWrapping.Wrap },
            IsChecked = selection.IncludesGenericType(type),
            Margin = new Thickness(3),
        })).ToList();
        var list = new StackPanel();
        foreach (var (_, check) in options)
        {
            list.Children.Add(check);
        }

        search.TextChanged += (_, _) =>
        {
            foreach (var (name, check) in options)
            {
                check.Visibility = name.Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase)
                    ? Visibility.Visible : Visibility.Collapsed;
            }
        };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        var cancel = Theme.Secondary("Cancel");
        cancel.IsCancel = true;
        var save = Theme.Primary("Save");
        save.IsDefault = true;
        buttons.Children.Add(save);
        buttons.Children.Add(cancel);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        save.Click += (_, _) => dialog.DialogResult = true;

        if (dialog.ShowDialog() != true)
        {
            return null;
        }

        var edited = new Dictionary<string, bool>(selection.GenericShading, StringComparer.Ordinal);
        foreach (var (name, check) in options)
        {
            var include = check.IsChecked == true;
            if (include == SimplifierRules.IsBalcony(name))
            {
                edited.Remove(name);
            }
            else
            {
                edited[name] = include;
            }
        }

        return selection with { GenericShading = edited };
    }
}
