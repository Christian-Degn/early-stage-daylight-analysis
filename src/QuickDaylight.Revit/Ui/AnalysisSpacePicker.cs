using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace QuickDaylight.Revit.Ui;

internal sealed class AnalysisSpaceRow(string id, string number, string name, string level, bool included) : INotifyPropertyChanged
{
    public string Id { get; } = id;
    public string Number { get; } = number;
    public string Name { get; } = name;
    public string Level { get; } = level;

    public bool Included
    {
        get => included;
        set
        {
            if (value != included)
            {
                included = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Included)));
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

internal static class AnalysisSpacePicker
{
    public static HashSet<string>? Select(Window owner, string zoneNames, List<AnalysisSpaceRow> rows)
    {
        var dialog = new Window
        {
            Owner = owner,
            Title = $"Select {zoneNames.ToLowerInvariant()} for analysis",
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 760,
            Height = 560,
            MinWidth = 540,
            MinHeight = 340,
            ShowInTaskbar = false,
            Resources = Theme.Resources(),
        };
        var view = new ListCollectionView(rows);
        var filter = new TextBox();
        view.Filter = item =>
        {
            var row = (AnalysisSpaceRow)item;
            var query = filter.Text.Trim();
            return row.Number.Contains(query, StringComparison.OrdinalIgnoreCase)
                || row.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                || row.Level.Contains(query, StringComparison.CurrentCultureIgnoreCase);
        };
        filter.TextChanged += (_, _) => view.Refresh();

        var table = new DataGrid
        {
            ItemsSource = view,
            AutoGenerateColumns = false,
            CanUserAddRows = false,
            CanUserDeleteRows = false,
            IsReadOnly = true,
            EnableRowVirtualization = true,
            Margin = new Thickness(0, 10, 0, 10),
        };
        var checkBox = new FrameworkElementFactory(typeof(CheckBox));
        checkBox.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        checkBox.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        checkBox.SetBinding(System.Windows.Automation.AutomationProperties.NameProperty, new Binding(nameof(AnalysisSpaceRow.Number))
        {
            StringFormat = "Include {0}",
        });
        checkBox.SetBinding(CheckBox.IsCheckedProperty, new Binding(nameof(AnalysisSpaceRow.Included))
        {
            Mode = BindingMode.TwoWay,
            UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged,
        });
        table.Columns.Add(new DataGridTemplateColumn { Header = "Include", Width = 74, CanUserSort = false, CellTemplate = new DataTemplate { VisualTree = checkBox } });
        var numberColumn = AddColumn("Number", nameof(AnalysisSpaceRow.Number), new DataGridLength(94));
        AddColumn("Name", nameof(AnalysisSpaceRow.Name), new DataGridLength(1, DataGridLengthUnitType.Star));
        AddColumn("Level", nameof(AnalysisSpaceRow.Level), new DataGridLength(2, DataGridLengthUnitType.Star));
        SortByNumber(ListSortDirection.Ascending);
        table.Sorting += (_, args) =>
        {
            if (args.Column != numberColumn)
            {
                if (view.CustomSort is not null)
                {
                    view.CustomSort = null;
                }

                return;
            }

            args.Handled = true;
            SortByNumber(numberColumn.SortDirection == ListSortDirection.Ascending
                ? ListSortDirection.Descending : ListSortDirection.Ascending);
        };

        var selected = rows.Where(row => row.Included).Select(row => row.Id).ToHashSet(StringComparer.Ordinal);
        var run = Theme.Primary("Run selected");
        var cancel = Theme.Secondary("Cancel");
        cancel.IsCancel = true;
        var status = Theme.Muted("");
        var all = Theme.Secondary("Include shown");
        all.Click += (_, _) =>
        {
            foreach (AnalysisSpaceRow row in view)
            {
                row.Included = true;
            }
        };
        var clear = Theme.Secondary("Clear selection");
        clear.Click += (_, _) =>
        {
            foreach (var row in rows)
            {
                row.Included = false;
            }
        };
        foreach (var row in rows)
        {
            row.PropertyChanged += (_, _) =>
            {
                if (row.Included)
                {
                    selected.Add(row.Id);
                }
                else
                {
                    selected.Remove(row.Id);
                }
                UpdateStatus();
            };
        }
        run.Click += (_, _) => dialog.DialogResult = true;
        UpdateStatus();

        var top = new StackPanel();
        top.Children.Add(Theme.Field("Filter", filter, 65, "Find by number, name or level."));
        top.Children.Add(Theme.Row(all, clear));
        var buttons = new DockPanel();
        DockPanel.SetDock(cancel, Dock.Right);
        buttons.Children.Add(cancel);
        DockPanel.SetDock(run, Dock.Right);
        buttons.Children.Add(run);
        buttons.Children.Add(status);

        var layout = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(top, Dock.Top);
        layout.Children.Add(top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        layout.Children.Add(buttons);
        layout.Children.Add(table);
        dialog.Content = layout;
        return dialog.ShowDialog() == true ? selected : null;

        DataGridTextColumn AddColumn(string heading, string property, DataGridLength width)
        {
            var column = new DataGridTextColumn { Header = heading, Binding = new Binding(property), Width = width };
            table.Columns.Add(column);
            return column;
        }

        void SortByNumber(ListSortDirection direction)
        {
            view.CustomSort = Comparer<AnalysisSpaceRow>.Create((left, right) =>
            {
                var byNumber = CompareNumbers(left.Number, right.Number);
                return byNumber != 0
                    ? direction == ListSortDirection.Ascending ? byNumber : -byNumber
                    : StringComparer.Ordinal.Compare(left.Id, right.Id);
            });
            foreach (var column in table.Columns)
            {
                column.SortDirection = column == numberColumn ? direction : null;
            }
        }

        void UpdateStatus()
        {
            run.IsEnabled = selected.Count > 0;
            status.Text = $"{selected.Count} of {rows.Count} selected";
        }
    }
    /// <summary>Compares digit runs numerically without imposing an integer size limit on room labels.</summary>
    private static int CompareNumbers(string left, string right)
    {
        var i = 0;
        var j = 0;
        while (i < left.Length && j < right.Length)
        {
            if (char.IsAsciiDigit(left[i]) && char.IsAsciiDigit(right[j]))
            {
                var leftStart = i;
                var rightStart = j;
                while (i < left.Length && char.IsAsciiDigit(left[i]))
                {
                    i++;
                }

                while (j < right.Length && char.IsAsciiDigit(right[j]))
                {
                    j++;
                }

                var leftDigits = left.AsSpan(leftStart, i - leftStart).TrimStart('0');
                var rightDigits = right.AsSpan(rightStart, j - rightStart).TrimStart('0');
                var length = leftDigits.Length.CompareTo(rightDigits.Length);
                if (length != 0)
                {
                    return length;
                }

                var value = leftDigits.SequenceCompareTo(rightDigits);
                if (value != 0)
                {
                    return value;
                }
            }
            else
            {
                var letter = char.ToUpperInvariant(left[i++]).CompareTo(char.ToUpperInvariant(right[j++]));
                if (letter != 0)
                {
                    return letter;
                }
            }
        }

        var remaining = (left.Length - i).CompareTo(right.Length - j);
        return remaining != 0 ? remaining : StringComparer.OrdinalIgnoreCase.Compare(left, right);
    }

}
