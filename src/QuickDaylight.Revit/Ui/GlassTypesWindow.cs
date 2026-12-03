using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using QuickDaylight.Core.Materials;

namespace QuickDaylight.Revit.Ui;

internal static class GlassTypesWindow
{
    public static List<ProjectGlassType>? Edit(Window owner, IReadOnlyList<ProjectGlassType> catalog)
    {
        var rows = new ObservableCollection<GlassRow>(catalog.Select(type => new GlassRow(type.Id, type.Name,
            type.Lt.ToString("0.00", CultureInfo.CurrentCulture))));
        var grid = new DataGrid
        {
            AutoGenerateColumns = false,
            CanUserAddRows = false,
            CanUserDeleteRows = false,
            CanUserSortColumns = false,
            ItemsSource = rows,
            SelectionUnit = DataGridSelectionUnit.Cell,
            Margin = new Thickness(0, 0, 0, 12),
        };
        grid.Columns.Add(Column("Glass type", nameof(GlassRow.Name), new DataGridLength(1, DataGridLengthUnitType.Star)));
        grid.Columns.Add(Column("LT (0.01–1.00)", nameof(GlassRow.Lt), new DataGridLength(140)));
        var dialog = new Window
        {
            Title = "Edit glass types – Dagslys",
            Owner = owner,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 540,
            Height = 410,
            MinWidth = 390,
            MinHeight = 300,
            ShowInTaskbar = false,
            Resources = Theme.Resources(),
        };
        var buttons = new DockPanel();
        var add = Theme.Secondary("Add glass type");
        DockPanel.SetDock(add, Dock.Left);
        buttons.Children.Add(add);
        var cancel = Theme.Secondary("Cancel");
        cancel.IsCancel = true;
        DockPanel.SetDock(cancel, Dock.Right);
        buttons.Children.Add(cancel);
        var save = Theme.Primary("Save");
        save.IsDefault = true;
        save.Margin = new Thickness(8, 0, 8, 0);
        DockPanel.SetDock(save, Dock.Right);
        buttons.Children.Add(save);
        buttons.Children.Add(new Border());

        var status = Theme.Muted("");
        status.TextWrapping = TextWrapping.Wrap;
        var hint = Theme.Muted("Changes apply to all assignments of that glass type. The first row is the project default.");
        hint.Margin = new Thickness(0, 0, 0, 10);
        var root = new DockPanel { Margin = new Thickness(18) };
        DockPanel.SetDock(hint, Dock.Top);
        root.Children.Add(hint);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(status);
        root.Children.Add(grid);
        dialog.Content = root;

        add.Click += (_, _) =>
        {
            var row = new GlassRow(Guid.NewGuid().ToString("N"), "", "");
            rows.Add(row);
            grid.ScrollIntoView(row);
            grid.CurrentCell = new DataGridCellInfo(row, grid.Columns[0]);
            grid.Focus();
            grid.BeginEdit();
        };
        List<ProjectGlassType>? result = null;
        save.Click += (_, _) =>
        {
            if (!grid.CommitEdit(DataGridEditingUnit.Cell, true) || !grid.CommitEdit(DataGridEditingUnit.Row, true))
            {
                return;
            }

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var proposed = new List<ProjectGlassType>();
            for (var index = 0; index < rows.Count; index++)
            {
                var row = rows[index];
                var name = row.Name.Trim();
                if (name.Length == 0 || !names.Add(name))
                {
                    status.Text = $"Enter a unique name in row {index + 1}.";
                    return;
                }

                if (!double.TryParse(row.Lt.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var lt)
                    || !double.IsFinite(lt) || lt is < 0.01 or > 1)
                {
                    status.Text = $"Enter an LT from 0.01 to 1.00 in row {index + 1}.";
                    return;
                }

                proposed.Add(new ProjectGlassType(row.Id, name, Math.Round(lt, 2, MidpointRounding.AwayFromZero)));
            }

            result = proposed;
            dialog.DialogResult = true;
        };
        return dialog.ShowDialog() == true ? result : null;
    }

    private static DataGridTextColumn Column(string header, string path, DataGridLength width) => new()
    {
        Header = header,
        Binding = new Binding(path) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged },
        Width = width,
    };

    private sealed class GlassRow(string id, string name, string lt)
    {
        public string Id { get; } = id;
        public string Name { get; set; } = name;
        public string Lt { get; set; } = lt;
    }
}
