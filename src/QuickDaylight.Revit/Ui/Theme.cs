using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Button = System.Windows.Controls.Button;
using WColor = System.Windows.Media.Color;

namespace QuickDaylight.Revit.Ui;

/// <summary>
/// Look of the Dagslys window, after the INGENIØR'NE design manual: a white / light grey foundation, the blue base
/// for the header and text, Light Taupe as the spot colour that marks what can be clicked, Roboto Slab for headings
/// and buttons.
/// </summary>
internal static class Theme
{
    // Fundamentet
    public static readonly WColor White = WColor.FromRgb(0xFF, 0xFF, 0xFF);
    public static readonly WColor GhostWhite = WColor.FromRgb(0xF9, 0xF9, 0xF9);
    public static readonly WColor AntiFlash = WColor.FromRgb(0xF0, 0xF0, 0xF0);

    // Den blå base
    public static readonly WColor DarkSlate = WColor.FromRgb(0x2B, 0x47, 0x52);
    public static readonly WColor Feldgrau = WColor.FromRgb(0x3F, 0x58, 0x65);
    public static readonly WColor Cadet = WColor.FromRgb(0x49, 0x60, 0x6D);
    public static readonly WColor DarkElectricBlue = WColor.FromRgb(0x58, 0x6E, 0x7B);

    // Spot farver
    public static readonly WColor LightTaupe = WColor.FromRgb(0xA1, 0x9C, 0x62);
    public static readonly WColor Manatee = WColor.FromRgb(0x9B, 0x9B, 0x9B);

    /// <summary>Light Taupe, darker: hover on the spot colour.</summary>
    public static readonly WColor TaupeDark = WColor.FromRgb(0x87, 0x82, 0x4E);

    /// <summary>Light Taupe, very light: selected rows and hover backgrounds.</summary>
    public static readonly WColor TaupeLight = WColor.FromRgb(0xEC, 0xEA, 0xDC);

    public static readonly FontFamily Heading = new("Roboto Slab, Segoe UI");
    public static readonly FontFamily Body = new("Segoe UI");

    public static SolidColorBrush Brush(WColor c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    /// <summary>Implicit styles for the window: buttons, inputs, tables.</summary>
    public static ResourceDictionary Resources()
    {
        var r = new ResourceDictionary
        {
            [typeof(Button)] = ButtonStyle(primary: false),
            [typeof(TextBox)] = new Style(typeof(TextBox))
            {
                Setters =
                {
                    new Setter(Control.PaddingProperty, new Thickness(4, 2, 4, 2)),
                    new Setter(Control.BorderBrushProperty, Brush(Manatee)),
                    new Setter(Control.ForegroundProperty, Brush(DarkSlate)),
                },
            },
            [typeof(CheckBox)] = new Style(typeof(CheckBox)) { Setters = { new Setter(Control.ForegroundProperty, Brush(DarkSlate)) } },
            [typeof(RadioButton)] = new Style(typeof(RadioButton)) { Setters = { new Setter(Control.ForegroundProperty, Brush(DarkSlate)) } },
            [typeof(TextBlock)] = new Style(typeof(TextBlock)) { Setters = { new Setter(TextBlock.ForegroundProperty, Brush(DarkSlate)) } },
        };
        r[PrimaryKey] = ButtonStyle(primary: true);
        r[typeof(DataGridColumnHeader)] = new Style(typeof(DataGridColumnHeader))
        {
            Setters =
            {
                new Setter(Control.BackgroundProperty, Brush(AntiFlash)),
                new Setter(Control.ForegroundProperty, Brush(Feldgrau)),
                new Setter(Control.FontFamilyProperty, Heading),
                new Setter(Control.FontWeightProperty, FontWeights.SemiBold),
                new Setter(Control.PaddingProperty, new Thickness(8, 6, 8, 6)),
                new Setter(Control.BorderBrushProperty, Brush(White)),
                new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 1, 0)),
            },
        };
        r[typeof(DataGridCell)] = new Style(typeof(DataGridCell))
        {
            Setters =
            {
                new Setter(Control.PaddingProperty, new Thickness(8, 3, 8, 3)),
                new Setter(Control.BorderThicknessProperty, new Thickness(0)),
                new Setter(Control.TemplateProperty, CellTemplate()),
            },
            Triggers =
            {
                new Trigger
                {
                    Property = DataGridCell.IsSelectedProperty,
                    Value = true,
                    Setters =
                    {
                        new Setter(Control.BackgroundProperty, Brush(TaupeLight)),
                        new Setter(Control.ForegroundProperty, Brush(DarkSlate)),
                    },
                },
            },
        };
        return r;
    }

    private static readonly object PrimaryKey = "QuickDaylight.PrimaryButton";

    /// <summary>A button in the spot colour (the main action of a panel).</summary>
    public static Button Primary(string text)
    {
        var b = new Button { Content = text };
        b.SetResourceReference(FrameworkElement.StyleProperty, PrimaryKey);
        return b;
    }

    /// <summary>A plain button (outlined in the blue base).</summary>
    public static Button Secondary(string text) => new() { Content = text };

    private static Style ButtonStyle(bool primary)
    {
        var border = new FrameworkElementFactory(typeof(Border), "border");
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        content.SetBinding(FrameworkElement.MarginProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.AppendChild(content);

        var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
        template.Triggers.Add(new Trigger
        {
            Property = UIElement.IsMouseOverProperty,
            Value = true,
            Setters = { new Setter(Control.BackgroundProperty, Brush(primary ? TaupeDark : TaupeLight)) },
        });
        template.Triggers.Add(new Trigger
        {
            Property = UIElement.IsEnabledProperty,
            Value = false,
            Setters = { new Setter(UIElement.OpacityProperty, 0.45) },
        });

        return new Style(typeof(Button))
        {
            Setters =
            {
                new Setter(Control.TemplateProperty, template),
                new Setter(Control.BackgroundProperty, Brush(primary ? LightTaupe : White)),
                new Setter(Control.BorderBrushProperty, Brush(primary ? LightTaupe : DarkElectricBlue)),
                new Setter(Control.ForegroundProperty, Brush(primary ? White : Feldgrau)),
                new Setter(Control.FontFamilyProperty, Heading),
                new Setter(Control.FontWeightProperty, primary ? FontWeights.SemiBold : FontWeights.Normal),
                new Setter(Control.PaddingProperty, new Thickness(14, 5, 14, 5)),
                new Setter(FrameworkElement.MarginProperty, new Thickness(0, 0, 8, 0)),
                new Setter(FrameworkElement.MinWidthProperty, 70.0),
                new Setter(FrameworkElement.CursorProperty, System.Windows.Input.Cursors.Hand),
            },
        };
    }

    private static ControlTemplate CellTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        return new ControlTemplate(typeof(DataGridCell)) { VisualTree = border };
    }

    /// <summary>Section heading in the side panel (Roboto Slab, blue base).</summary>
    public static TextBlock Section(string text, bool first = false) => new()
    {
        Text = text,
        FontFamily = Heading,
        FontSize = 15,
        FontWeight = FontWeights.SemiBold,
        Foreground = Brush(DarkSlate),
        Margin = new Thickness(0, first ? 0 : 20, 0, 6),
    };

    /// <summary>Small explanatory text.</summary>
    public static TextBlock Muted(string text) => new()
    {
        Text = text,
        FontSize = 11.5,
        Foreground = Brush(DarkElectricBlue),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 2, 0, 4),
    };

    public static TextBlock Text(string text, double size = 13, bool bold = false) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        Foreground = Brush(DarkSlate),
        TextWrapping = TextWrapping.Wrap,
    };

    /// <summary>A label + control row with a fixed label width.</summary>
    public static Grid Field(string label, UIElement control, double labelWidth = 130, string? hint = null)
    {
        var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelWidth) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Foreground = Brush(Feldgrau) };
        if (hint is not null)
        {
            l.ToolTip = hint;
        }

        g.Children.Add(l);
        Grid.SetColumn(control, 1);
        g.Children.Add(control);
        return g;
    }

    public static StackPanel Row(params UIElement[] items)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
        foreach (var i in items)
        {
            row.Children.Add(i);
        }

        return row;
    }

    /// <summary>A colour swatch for legends.</summary>
    public static Border Swatch(WColor c, double w = 16, double h = 12) => new()
    {
        Width = w,
        Height = h,
        Background = Brush(c),
        BorderBrush = Brush(Manatee),
        BorderThickness = new Thickness(0.5),
        Margin = new Thickness(0, 0, 6, 0),
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>
    /// The INGENIØR'NE logo (white version, for the blue header) from the embedded SVG. Null if it cannot be read.
    /// </summary>
    public static UIElement? Logo(double height)
    {
        try
        {
            using var stream = typeof(Theme).Assembly.GetManifestResourceStream("QuickDaylight.Logo.svg");
            if (stream is null)
            {
                return null;
            }

            var svg = new StreamReader(stream).ReadToEnd();
            var fills = Regex.Matches(svg, @"\.(st\d)\s*\{\s*fill:\s*(#[0-9a-fA-F]{3,6})")
                .ToDictionary(m => m.Groups[1].Value, m => (WColor)ColorConverter.ConvertFromString(m.Groups[2].Value.Length == 4 ? "#" + string.Concat(m.Groups[2].Value.Skip(1).Select(ch => $"{ch}{ch}")) : m.Groups[2].Value));
            var group = new DrawingGroup();
            foreach (Match m in Regex.Matches(svg, @"<path class=""(st\d)"" d=""([^""]+)"""))
            {
                var color = fills.TryGetValue(m.Groups[1].Value, out var c) ? c : White;
                group.Children.Add(new GeometryDrawing(Brush(color), null, Geometry.Parse(m.Groups[2].Value)));
            }

            group.Freeze();
            return new System.Windows.Controls.Image { Source = new DrawingImage(group), Height = height, Stretch = Stretch.Uniform };
        }
        catch (Exception ex) when (ex is FormatException or IOException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }
}
