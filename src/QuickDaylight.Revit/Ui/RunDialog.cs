using System.Windows;
using System.Windows.Controls;
using Autodesk.Revit.UI;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using RadioButton = System.Windows.Controls.RadioButton;
using TextBox = System.Windows.Controls.TextBox;

namespace QuickDaylight.Revit.Ui;

/// <summary>A plan view the user can choose for tags.</summary>
internal sealed record PlanViewChoice(string UniqueId, string Label, bool Checked);

/// <summary>A level the user can analyse: its rooms are the scope, the whole building is still the geometry.</summary>
internal sealed record LevelChoice(string UniqueId, string Name, int Count);

internal sealed record RunChoices(bool SelectedOnly, bool PlaceTags, bool AvfHeatmap, bool FilledRegionHeatmap, bool CategoryViews, List<string> PlanViews)
{
    /// <summary>Level whose Spaces are analysed (UniqueId), or null for the default scope / selection.</summary>
    public string? Level { get; init; }

    /// <summary>Optional name of the run (a design option); named runs are kept in the local store until deleted.</summary>
    public string? RunName { get; init; }
}

/// <summary>Start dialog for Run (Live): scope, tags and plan views.</summary>
internal static class RunDialog
{
    public static RunChoices? Show(
        UIApplication uiapp,
        string preset,
        string defaultScopeLabel,
        int selectedCount,
        Model.ProjectSettings settings,
        IReadOnlyList<PlanViewChoice> views,
        IReadOnlyList<LevelChoice> levels,
        string? suggestedLevel)
    {
        var w = WindowHelper.Create(uiapp, $"Early Stage Daylight – Run ({preset})", 560, 720);
        var root = new DockPanel { Margin = new Thickness(12) };

        var top = new StackPanel();
        top.Children.Add(new TextBlock { Text = "Spaces to analyse", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        var levelIndex = levels.ToList().FindIndex(l => l.UniqueId == suggestedLevel);
        var all = new RadioButton { Content = defaultScopeLabel, IsChecked = selectedCount == 0 && levelIndex < 0, Margin = new Thickness(0, 2, 0, 2) };
        var onLevel = new RadioButton
        {
            Content = "On level:",
            IsChecked = selectedCount == 0 && levelIndex >= 0,
            IsEnabled = levels.Count > 0,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 2, 8, 2),
        };
        var levelBox = new ComboBox
        {
            ItemsSource = levels.Select(l => $"{l.Name} ({l.Count})").ToList(),
            SelectedIndex = Math.Max(0, levelIndex),
            Width = 260,
            IsEnabled = levels.Count > 0,
        };
        levelBox.SelectionChanged += (_, _) => onLevel.IsChecked = true;
        var levelRow = new StackPanel { Orientation = Orientation.Horizontal };
        levelRow.Children.Add(onLevel);
        levelRow.Children.Add(levelBox);
        var selected = new RadioButton
        {
            Content = $"Selected Spaces ({selectedCount})" + (selectedCount == 0 ? " – select Spaces or Space tags first" : ""),
            IsChecked = selectedCount > 0,
            IsEnabled = selectedCount > 0,
            Margin = new Thickness(0, 2, 0, 2),
        };
        top.Children.Add(all);
        top.Children.Add(levelRow);
        top.Children.Add(selected);
        top.Children.Add(new TextBlock
        {
            Text = "Only the chosen Spaces are analysed; the whole building is still the geometry (other storeys and wings shade).",
            TextWrapping = TextWrapping.Wrap,
            Foreground = System.Windows.Media.Brushes.Gray,
            Margin = new Thickness(0, 2, 0, 0),
        });
        var nameBox = new TextBox { Width = 300 };
        var nameRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        nameRow.Children.Add(new TextBlock { Text = "Run name (optional): ", VerticalAlignment = VerticalAlignment.Center });
        nameRow.Children.Add(nameBox);
        top.Children.Add(nameRow);
        top.Children.Add(new TextBlock
        {
            Text = "E.g. \"Option A – larger windows\". Named runs are kept until deleted; the last 20 others are kept automatically.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = System.Windows.Media.Brushes.Gray,
            Margin = new Thickness(0, 2, 0, 0),
        });
        top.Children.Add(new TextBlock { Text = "Plan output", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 4) });
        var heatmap = new CheckBox { Content = "Heatmap (analysis display, fast)", IsChecked = settings.AvfHeatmap, Margin = new Thickness(0, 2, 0, 2) };
        var regions = new CheckBox { Content = "Heatmap as filled regions with legend (saved in the model, for sheets; slower)", IsChecked = settings.FilledRegionHeatmap, Margin = new Thickness(0, 2, 0, 2) };
        var tags = new CheckBox { Content = "Space tags (sDA %)", IsChecked = settings.PlaceTags, Margin = new Thickness(0, 2, 0, 2) };
        var category = new CheckBox { Content = "Category views (copies coloured Passed / Uncertain / Underperforming)", IsChecked = settings.CategoryViews, Margin = new Thickness(0, 2, 0, 2) };
        top.Children.Add(heatmap);
        top.Children.Add(regions);
        top.Children.Add(tags);
        top.Children.Add(category);
        top.Children.Add(new TextBlock { Text = "in these plan views:", Margin = new Thickness(0, 8, 0, 4) });

        var list = new StackPanel();
        var boxes = new List<(CheckBox Box, PlanViewChoice View)>();
        foreach (var v in views)
        {
            var box = new CheckBox { Content = v.Label, IsChecked = v.Checked, Margin = new Thickness(4, 1, 0, 1) };
            boxes.Add((box, v));
            list.Children.Add(box);
        }

        var scroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, BorderThickness = new Thickness(1) };

        var run = WindowHelper.Button("Run", primary: true);
        var cancel = WindowHelper.Button("Cancel");
        cancel.IsCancel = true;
        run.Click += (_, _) => w.DialogResult = true;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(run);
        buttons.Children.Add(cancel);

        var note = new TextBlock
        {
            Text = "Revit stays usable while the analysis runs. Results are written to the Spaces when it finishes.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = System.Windows.Media.Brushes.Gray,
            Margin = new Thickness(0, 8, 0, 0),
        };

        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        DockPanel.SetDock(note, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(buttons);
        root.Children.Add(note);
        root.Children.Add(scroll);
        w.Content = root;

        if (w.ShowDialog() != true)
        {
            return null;
        }

        return new RunChoices(
            selected.IsChecked == true,
            tags.IsChecked == true,
            heatmap.IsChecked == true,
            regions.IsChecked == true,
            category.IsChecked == true,
            boxes.Where(b => b.Box.IsChecked == true).Select(b => b.View.UniqueId).ToList())
        {
            Level = onLevel.IsChecked == true && levelBox.SelectedIndex >= 0 ? levels[levelBox.SelectedIndex].UniqueId : null,
            RunName = string.IsNullOrWhiteSpace(nameBox.Text) ? null : nameBox.Text.Trim(),
        };
    }
}

/// <summary>Modeless progress window with a Cancel button.</summary>
internal sealed class ProgressWindow
{
    private readonly Window _window;
    private readonly ProgressBar _bar;
    private readonly TextBlock _text;

    public ProgressWindow(UIApplication uiapp, string title, Action cancel)
    {
        _window = WindowHelper.Create(uiapp, title, 460, 150);
        _window.ResizeMode = ResizeMode.NoResize;
        _bar = new ProgressBar { Height = 18, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 8, 0, 8) };
        _text = new TextBlock { Text = "Starting…" };
        var stop = WindowHelper.Button("Cancel");
        stop.HorizontalAlignment = HorizontalAlignment.Right;
        stop.Click += (_, _) =>
        {
            stop.IsEnabled = false;
            _text.Text = "Cancelling…";
            cancel();
        };
        var panel = new StackPanel { Margin = new Thickness(12) };
        panel.Children.Add(_text);
        panel.Children.Add(_bar);
        panel.Children.Add(stop);
        _window.Content = panel;
        _window.Closing += (_, e) => e.Cancel = !_closable;
    }

    private bool _closable;

    public void Show() => _window.Show();

    /// <summary>Thread-safe update.</summary>
    public void Report(double fraction, string text) =>
        _window.Dispatcher.BeginInvoke(() =>
        {
            _bar.Value = Math.Clamp(fraction, 0, 1);
            _text.Text = text;
        });

    /// <summary>Thread-safe close.</summary>
    public void Close() =>
        _window.Dispatcher.BeginInvoke(() =>
        {
            _closable = true;
            _window.Close();
        });
}
