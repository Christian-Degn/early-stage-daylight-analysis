using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using QuickDaylight.Core.Output;
using WColor = System.Windows.Media.Color;

namespace QuickDaylight.Revit.Ui;

internal static class PreviewColorPicker
{
    private static readonly WColor[] Palette =
    [
        WColor.FromRgb(0, 102, 187), WColor.FromRgb(221, 88, 16), WColor.FromRgb(143, 58, 158),
        WColor.FromRgb(0, 132, 112), WColor.FromRgb(190, 49, 80), WColor.FromRgb(160, 113, 0),
        WColor.FromRgb(70, 63, 151), WColor.FromRgb(84, 132, 27), WColor.FromRgb(0, 129, 158),
        WColor.FromRgb(174, 85, 145), WColor.FromRgb(112, 69, 37), WColor.FromRgb(213, 147, 12),
    ];

    public static WColor DefaultColor(int index)
    {
        var color = Palette[index % Palette.Length];
        if (index < Palette.Length)
        {
            return color;
        }

        var amount = Math.Min(0.24 + 0.08 * (index / Palette.Length - 1), 0.64);
        return WColor.FromRgb((byte)(color.R + (255 - color.R) * amount),
            (byte)(color.G + (255 - color.G) * amount), (byte)(color.B + (255 - color.B) * amount));
    }

    public static bool Edit(Window owner, string name, WColor current, out Rgb? color)
    {
        var dialog = new Window
        {
            Owner = owner,
            Title = $"Preview color – {name}",
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.Height,
            Width = 370,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Resources = Theme.Resources(),
        };
        var panel = new StackPanel { Margin = new Thickness(18) };
        dialog.Content = panel;
        var label = new TextBlock { Text = "Hex color", Margin = new Thickness(0, 0, 0, 4) };
        var value = new TextBox { Text = Hex(new Rgb(current.R, current.G, current.B)), MaxLength = 7 };
        AutomationProperties.SetLabeledBy(value, label);
        panel.Children.Add(label);
        panel.Children.Add(value);

        var palette = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        panel.Children.Add(palette);
        foreach (var sample in Palette)
        {
            var hex = Hex(new Rgb(sample.R, sample.G, sample.B));
            var swatch = Swatch(sample, hex);
            swatch.Click += (_, _) => value.Text = hex;
            palette.Children.Add(swatch);
        }

        var status = Theme.Muted("");
        panel.Children.Add(status);
        var actions = new DockPanel { Margin = new Thickness(0, 8, 0, 0), LastChildFill = false };
        panel.Children.Add(actions);
        var reset = Theme.Secondary("Use default");
        DockPanel.SetDock(reset, Dock.Left);
        actions.Children.Add(reset);
        var save = Theme.Primary("Apply");
        save.IsDefault = true;
        DockPanel.SetDock(save, Dock.Right);
        actions.Children.Add(save);
        var cancel = Theme.Secondary("Cancel");
        cancel.IsCancel = true;
        cancel.Margin = new Thickness(0, 0, 6, 0);
        DockPanel.SetDock(cancel, Dock.Right);
        actions.Children.Add(cancel);

        Rgb? selected = null;
        reset.Click += (_, _) => dialog.DialogResult = true;
        save.Click += (_, _) =>
        {
            var hex = value.Text.Trim().TrimStart('#');
            if (hex.Length != 6 || !uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgb))
            {
                status.Text = "Enter six hex digits, for example #0066BB.";
                value.Focus();
                return;
            }

            selected = new Rgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
            dialog.DialogResult = true;
        };
        dialog.Loaded += (_, _) => { value.Focus(); value.SelectAll(); };
        var accepted = dialog.ShowDialog() == true;
        color = selected;
        return accepted;
    }

    public static Button Swatch(WColor color, string label)
    {
        var button = new Button
        {
            Content = new Border { Width = 18, Height = 14, Background = Theme.Brush(color) },
            Padding = new Thickness(1),
            MinWidth = 0,
            Margin = new Thickness(0, 0, 6, 4),
            ToolTip = label,
        };
        AutomationProperties.SetName(button, label);
        return button;
    }

    private static string Hex(Rgb rgb) => $"#{rgb.R:X2}{rgb.G:X2}{rgb.B:X2}";
}
