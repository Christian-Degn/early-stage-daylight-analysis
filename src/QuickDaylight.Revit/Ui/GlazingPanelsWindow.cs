using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using QuickDaylight.Core.Materials;
using QuickDaylight.Revit.Model;
using PanelRect = QuickDaylight.Core.Geometry.Rect;

namespace QuickDaylight.Revit.Ui;

internal static class GlazingPanelsWindow
{
    public static GlazingPanelOverride? Choose(Window owner, WindowPanelGeometry geometry, OverrideSet overrides,
        GlazingPanelOverride target, string? windowType)
    {
        var dialog = CreateDialog(owner, $"Treat as glazing — window {target.WindowElementId}", 900, 590);
        var rows = geometry.Panels.Select((panel, index) => new PanelRow(index + 1, panel)).ToList();
        var panels = new ListBox { ItemsSource = rows, DisplayMemberPath = nameof(PanelRow.Label), MinWidth = 290 };
        ScrollViewer.SetHorizontalScrollBarVisibility(panels, ScrollBarVisibility.Auto);
        var drawing = new Canvas { Background = Brushes.WhiteSmoke, MinHeight = 210, ClipToBounds = true };
        var body = new DockPanel { Margin = new Thickness(0, 10, 0, 12) };
        DockPanel.SetDock(panels, Dock.Right);
        body.Children.Add(panels);
        body.Children.Add(drawing);

        var types = overrides.GlassCatalog.ToList();
        var glass = new ComboBox { ItemsSource = types, DisplayMemberPath = nameof(ProjectGlassType.Label), MinWidth = 180 };
        var scope = new ComboBox { ItemsSource = new[] { "This window only", "Matching panel across this family type" }, SelectedIndex = 0 };
        var status = Theme.Muted("");
        status.TextWrapping = TextWrapping.Wrap;
        var apply = Theme.Primary("Apply");
        var cancel = Theme.Secondary("Cancel");
        cancel.IsCancel = true;
        var current = overrides.GlazingPanels.Where(rule => rule.LinkId == target.LinkId && rule.FamilyTypeId == target.FamilyTypeId
            && rule.MatchesWindow(target.WindowId!)).ToList();
        var choices = new StackPanel();
        choices.Children.Add(Theme.Field("Apply to", scope, 90));
        choices.Children.Add(Theme.Field("Glass type", glass, 90));
        choices.Children.Add(status);
        choices.Children.Add(Theme.Row(apply, cancel));
        var intro = Theme.Muted($"{target.FamilyType}\nSelect a panel in the window elevation or list.");
        intro.TextWrapping = TextWrapping.Wrap;
        dialog.Content = Layout(intro, choices, body);

        GlazingPanelOverride? result = null;
        apply.Click += (_, _) =>
        {
            if (panels.SelectedItem is not PanelRow row || glass.SelectedItem is not ProjectGlassType type || geometry.Match(row.Panel.Key) is null)
            {
                return;
            }

            result = target with
            {
                WindowId = scope.SelectedIndex == 0 ? target.WindowId : null,
                PanelKey = row.Panel.Key,
                PanelLabel = $"Panel {row.Number} · {row.Description}",
                GlassTypeId = type.Id,
            };
            dialog.DialogResult = true;
        };
        panels.SelectionChanged += (_, _) =>
        {
            SetGlassSelection();
            Draw();
        };
        scope.SelectionChanged += (_, _) => SetGlassSelection();
        glass.SelectionChanged += (_, _) => UpdateStatus();
        drawing.SizeChanged += (_, _) => Draw();
        SetGlassSelection();
        return dialog.ShowDialog() == true ? result : null;

        void SetGlassSelection()
        {
            var rule = panels.SelectedItem is PanelRow row
                ? current.Find(item => item.PanelKey == row.Panel.Key
                    && (scope.SelectedIndex == 0 ? item.WindowId == target.WindowId : item.WindowId is null))
                : null;
            glass.SelectedIndex = types.FindIndex(type => type.Id == (rule?.GlassTypeId ?? windowType));
            UpdateStatus();
        }

        void UpdateStatus()
        {
            var unique = panels.SelectedItem is PanelRow row && geometry.Match(row.Panel.Key) is not null;
            status.Text = geometry.Panels.Count == 0 ? "This window has no selectable rectangular panel faces."
                : panels.SelectedItem is null ? "Choose a panel and a glass type."
                : !unique ? "There are coincident panels with the same geometry. This panel cannot be matched uniquely."
                : "";
            apply.IsEnabled = unique && glass.SelectedItem is ProjectGlassType;
        }

        void Draw()
        {
            drawing.Children.Clear();
            var opening = geometry.Opening;
            if (opening.Width <= 0 || opening.Height <= 0 || drawing.ActualWidth <= 30 || drawing.ActualHeight <= 30)
            {
                return;
            }

            var scale = Math.Min((drawing.ActualWidth - 30) / opening.Width, (drawing.ActualHeight - 30) / opening.Height);
            var left = (drawing.ActualWidth - opening.Width * scale) / 2;
            var top = (drawing.ActualHeight - opening.Height * scale) / 2;
            var selected = panels.SelectedItem as PanelRow;
            AddShape(opening, Brushes.White, Brushes.DimGray, false);
            foreach (var row in rows.Where(row => row != selected).OrderByDescending(row => row.Panel.Outline.Area))
            {
                AddPanel(row, false);
            }

            if (selected is not null)
            {
                AddPanel(selected, true);
            }

            void AddPanel(PanelRow row, bool active)
            {
                var outline = row.Panel.Outline;
                var shape = AddShape(outline, active ? Brushes.LightSkyBlue : Brushes.Transparent,
                    active ? Brushes.DodgerBlue : Brushes.SlateGray, true);
                shape.ToolTip = row.Label;
                shape.MouseLeftButtonDown += (_, _) =>
                {
                    panels.SelectedItem = row;
                    panels.ScrollIntoView(row);
                };
                if (active)
                {
                    var label = new TextBlock { Text = row.Number.ToString(), Foreground = Brushes.MidnightBlue, IsHitTestVisible = false };
                    Canvas.SetLeft(label, left + ((outline.U0 + outline.U1) / 2 - opening.U0) * scale - 7);
                    Canvas.SetTop(label, top + (opening.V1 - (outline.V0 + outline.V1) / 2) * scale - 8);
                    drawing.Children.Add(label);
                }
            }

            Rectangle AddShape(PanelRect rect, Brush fill, Brush stroke, bool selectable)
            {
                var shape = new Rectangle
                {
                    Width = rect.Width * scale, Height = rect.Height * scale, Fill = fill, Stroke = stroke,
                    IsHitTestVisible = selectable,
                };
                Canvas.SetLeft(shape, left + (rect.U0 - opening.U0) * scale);
                Canvas.SetTop(shape, top + (opening.V1 - rect.V1) * scale);
                drawing.Children.Add(shape);
                return shape;
            }
        }
    }

    public static GlazingPanelOverride? Remove(Window owner, IReadOnlyList<GlazingPanelOverride> rules, OverrideSet overrides)
    {
        var dialog = CreateDialog(owner, "Review glazing overrides", 850, 420);
        var items = rules.Select(rule => new RuleRow(rule, overrides.PanelUse(rule, 0).GlassType)).ToList();
        var list = new ListBox { ItemsSource = items, DisplayMemberPath = nameof(RuleRow.Label), Margin = new Thickness(0, 8, 0, 12) };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Auto);
        var remove = Theme.Primary("Remove selected");
        remove.IsEnabled = false;
        var cancel = Theme.Secondary("Cancel");
        cancel.IsCancel = true;
        list.SelectionChanged += (_, _) => remove.IsEnabled = list.SelectedItem is RuleRow;
        remove.Click += (_, _) => dialog.DialogResult = true;
        var intro = Theme.Muted("Remove a correction to restore QuickDaylight’s automatic glazing classification for that panel.");
        intro.TextWrapping = TextWrapping.Wrap;
        dialog.Content = Layout(intro, Theme.Row(remove, cancel), list);
        return dialog.ShowDialog() == true && list.SelectedItem is RuleRow selected ? selected.Rule : null;
    }

    private static Window CreateDialog(Window owner, string title, int width, int height) => new()
    {
        Title = title, Owner = owner, Width = width, Height = height, MinWidth = 650, MinHeight = 360,
        WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Resources = Theme.Resources(),
    };

    private static DockPanel Layout(UIElement intro, UIElement controls, UIElement body)
    {
        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(intro, Dock.Top);
        root.Children.Add(intro);
        DockPanel.SetDock(controls, Dock.Bottom);
        root.Children.Add(controls);
        root.Children.Add(body);
        return root;
    }

    private sealed record PanelRow(int Number, WindowPanel Panel)
    {
        public string Description => $"{Panel.Label} ({Panel.Outline.Width:0.00} × {Panel.Outline.Height:0.00} m)";
        public string Label => $"{Number}. {Description} · depth {Panel.Depth:0.000} m";
    }

    private sealed record RuleRow(GlazingPanelOverride Rule, string Glass)
    {
        public string Label => $"{Rule.ScopeLabel} · {Rule.FamilyType} · {Rule.PanelLabel} · {Glass}";
    }
}
