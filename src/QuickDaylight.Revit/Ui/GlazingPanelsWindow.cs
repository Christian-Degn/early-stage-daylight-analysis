using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using QuickDaylight.Core.Materials;
using QuickDaylight.Revit.Model;
using PanelRect = QuickDaylight.Core.Geometry.Rect;

namespace QuickDaylight.Revit.Ui;

internal static class GlazingPanelsWindow
{
    public static List<GlazingPanelOverride>? Choose(Window owner, WindowPanelGeometry geometry, OverrideSet overrides,
        GlazingPanelOverride target)
    {
        var dialog = CreateDialog(owner, $"Treat as glazing — window {target.WindowElementId}", 900, 590);
        var rows = geometry.Panels.Select((panel, index) => new PanelRow(index + 1, panel)).ToList();
        var ambiguousKeys = rows.GroupBy(row => row.Panel.Key).Where(group => group.Count() > 1)
            .Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
        var panels = new ListBox
        {
            ItemsSource = rows, DisplayMemberPath = nameof(PanelRow.Label), MinWidth = 290, SelectionMode = SelectionMode.Extended,
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(panels, ScrollBarVisibility.Auto);
        var drawing = new Canvas { Background = Brushes.WhiteSmoke, MinHeight = 210, ClipToBounds = true };
        var body = new DockPanel { Margin = new Thickness(0, 10, 0, 12) };
        DockPanel.SetDock(panels, Dock.Right);
        body.Children.Add(panels);
        body.Children.Add(drawing);

        var types = new List<GlassChoice> { new(null, GlazingPanelOverride.FollowWindowLabel) };
        types.AddRange(overrides.GlassCatalog.Select(type => new GlassChoice(type.Id, type.Label)));
        var glass = new ComboBox { ItemsSource = types, DisplayMemberPath = nameof(GlassChoice.Label), MinWidth = 180, SelectedIndex = 0 };
        var scope = new ComboBox { ItemsSource = new[] { "This window only", "Matching panels across this family type" }, SelectedIndex = 0 };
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
        var intro = Theme.Muted($"{target.FamilyType}\nSelect panels in the elevation or list. Ctrl-click to add or remove a panel.");
        intro.TextWrapping = TextWrapping.Wrap;
        dialog.Content = Layout(intro, choices, body);

        List<GlazingPanelOverride>? result = null;
        string? ScopeWindowId() => scope.SelectedIndex == 0 ? target.WindowId : null;
        apply.Click += (_, _) =>
        {
            if (!apply.IsEnabled || glass.SelectedItem is not GlassChoice type)
            {
                return;
            }

            var windowId = ScopeWindowId();
            result = panels.SelectedItems.Cast<PanelRow>().OrderBy(row => row.Number).Select(row => target with
            {
                WindowId = windowId,
                PanelKey = row.Panel.Key,
                PanelLabel = $"Panel {row.Number} · {row.Description}",
                GlassTypeId = type.Id,
            }).ToList();
            dialog.DialogResult = true;
        };
        panels.SelectionChanged += (_, change) =>
        {
            if (panels.SelectedItems.Count == 1 && change.AddedItems.Count > 0)
            {
                SetGlassSelection();
            }

            UpdateStatus();
            Draw();
        };
        scope.SelectionChanged += (_, _) => SetGlassSelection();
        glass.SelectionChanged += (_, _) => UpdateStatus();
        drawing.SizeChanged += (_, _) => Draw();
        UpdateStatus();
        return dialog.ShowDialog() == true ? result : null;

        void SetGlassSelection()
        {
            var windowId = ScopeWindowId();
            var ids = panels.SelectedItems.Cast<PanelRow>().Select(row =>
                current.Find(item => item.PanelKey == row.Panel.Key && item.WindowId == windowId)?.GlassTypeId)
                .Distinct().ToList();
            glass.SelectedIndex = ids.Count == 1 ? types.FindIndex(type => type.Id == ids[0]) : ids.Count == 0 ? 0 : -1;
            UpdateStatus();
        }

        void UpdateStatus()
        {
            var count = panels.SelectedItems.Count;
            var ambiguous = panels.SelectedItems.Cast<PanelRow>().Any(row => ambiguousKeys.Contains(row.Panel.Key));
            status.Text = rows.Count == 0 ? "This window has no selectable rectangular panel faces."
                : count == 0 ? "Choose one or more panels."
                : ambiguous ? "The selection includes coincident panels that cannot be matched uniquely."
                : glass.SelectedIndex < 0 ? "Choose a glass type for the selected panels."
                : $"{count} panel(s) selected";
            apply.IsEnabled = count > 0 && !ambiguous && glass.SelectedItem is GlassChoice;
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
            var selected = panels.SelectedItems.Cast<PanelRow>().ToHashSet();
            AddShape(opening, Brushes.White, Brushes.DimGray, false);
            foreach (var row in rows.OrderByDescending(row => row.Panel.Outline.Area))
            {
                AddPanel(row, selected.Contains(row));
            }

            void AddPanel(PanelRow row, bool active)
            {
                var outline = row.Panel.Outline;
                var shape = AddShape(outline, active ? Brushes.LightSkyBlue : Brushes.Transparent,
                    active ? Brushes.DodgerBlue : Brushes.SlateGray, true);
                shape.ToolTip = row.Label;
                shape.MouseLeftButtonDown += (_, _) =>
                {
                    if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
                    {
                        if (panels.SelectedItems.Contains(row))
                        {
                            panels.SelectedItems.Remove(row);
                        }
                        else
                        {
                            panels.SelectedItems.Add(row);
                        }
                    }
                    else
                    {
                        if (panels.SelectedItems.Count > 1)
                        {
                            panels.SelectedItems.Clear();
                        }

                        panels.SelectedItem = row;
                    }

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

    private sealed record GlassChoice(string? Id, string Label);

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
