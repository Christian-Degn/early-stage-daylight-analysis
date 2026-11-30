using System.IO;
using System.Numerics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QuickDaylight.Core.Geometry;
using QuickDaylight.Core.Jobs;
using QuickDaylight.Core.Store;
using QuickDaylight.Revit.Ui;
using Rect = System.Windows.Rect;

// Offline render of the Dagslys window look (header, tabs, Analysis panel controls) with the real PlanView.
// Usage: UiPreview --job <job.json> --latest <latest.json> --out <file.png> [--rooms <name prefix>] [--z <cut height above floor>]
var options = Args(args);
if (!options.TryGetValue("job", out var jobPath) || !options.TryGetValue("out", out var outPath))
{
    Console.Error.WriteLine("Usage: UiPreview --job <job.json> [--latest <latest.json>] --out <file.png> [--rooms <name prefix>] [--z 1.0]");
    return 1;
}

var error = 0;
var thread = new Thread(() =>
{
    try
    {
        Render(jobPath, options.GetValueOrDefault("latest"), outPath, options.GetValueOrDefault("rooms"), double.Parse(options.GetValueOrDefault("z") ?? "1.0", System.Globalization.CultureInfo.InvariantCulture));
    }
    catch (Exception ex) when (ex is IOException or JsonException or FormatException)
    {
        Console.Error.WriteLine(ex.Message);
        error = 1;
    }
});
thread.SetApartmentState(ApartmentState.STA);
thread.Start();
thread.Join();
return error;

static Dictionary<string, string> Args(string[] args)
{
    var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    for (var i = 0; i + 1 < args.Length; i += 2)
    {
        d[args[i].TrimStart('-')] = args[i + 1];
    }

    return d;
}

static void Render(string jobPath, string? latestPath, string outPath, string? roomPrefix, double cutHeight)
{
    var job = JobDefinition.Load(jobPath);
    var latest = latestPath is null
        ? new LatestResults()
        : JsonSerializer.Deserialize<LatestResults>(File.ReadAllText(latestPath), Json.Options) ?? new LatestResults();

    // Rooms: the job's Spaces (optionally only those whose name starts with the prefix). Every result counts as current.
    var rooms = job.Spaces
        .Where(s => roomPrefix is null || s.Name.StartsWith(roomPrefix, StringComparison.OrdinalIgnoreCase))
        .Select(s => new PlanRoom(s.Id, s.Name.Split(' ')[0], string.Join(' ', s.Name.Split(' ').Skip(1)), s.FloorPolygon(), true, null))
        .ToList();
    var floorZ = job.Spaces.Count > 0 ? job.Spaces.Min(s => s.FloorZ) : 0;
    var context = new List<(Point2, Point2)>();
    var glass = new List<(Point2, Point2)>();
    foreach (var surface in job.Surfaces)
    {
        var cut = PlanSection.Cut(surface.Vertices.Select(v => new Vector3((float)v[0], (float)v[1], (float)v[2])).ToList(), floorZ + cutHeight);
        (surface.Material.StartsWith('g') ? glass : context).AddRange(cut);
    }

    var results = latest.Rooms.Values.Where(r => rooms.Any(x => x.Id == r.Id)).ToDictionary(r => r.Id);
    var plan = new PlanView();
    var data = new PlanData("level", "Level", rooms, [], job.NorthAngleDegrees, context, glass);

    var root = Window(plan, results);
    var size = new Size(1600, 900);
    root.Measure(size);
    root.Arrange(new Rect(size));
    plan.Show(data, results, new HashSet<string>(), fit: true);
    root.UpdateLayout();
    plan.Fit();
    root.UpdateLayout();
    Save(root, outPath);

    plan.Mode = PlanMode.Category;
    plan.Redraw();
    root.UpdateLayout();
    Save(root, Path.ChangeExtension(outPath, null) + "-category.png");
}

static UIElement Window(PlanView plan, Dictionary<string, StoredRoom> results)
{
    var header = new DockPanel { Background = Theme.Brush(Theme.DarkSlate), Height = 58 };
    var brand = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0, 0, 0) };
    if (Theme.Logo(22) is { } logo)
    {
        brand.Children.Add(logo);
        brand.Children.Add(new Border { Width = 1, Height = 26, Background = Theme.Brush(Theme.DarkElectricBlue), Margin = new Thickness(18, 0, 18, 0) });
    }

    brand.Children.Add(new TextBlock { Text = "Dagslys", FontFamily = Theme.Heading, FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center });
    header.Children.Add(brand);

    var tabs = new StackPanel { Orientation = Orientation.Horizontal };
    foreach (var (name, selected) in new[] { ("Model", false), ("Analysis", true), ("Results", false), ("Documentation", false) })
    {
        tabs.Children.Add(new Border
        {
            Child = new TextBlock { Text = name, FontFamily = Theme.Heading, FontSize = 14, Foreground = Brushes.White, Opacity = selected ? 1 : 0.75, FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal },
            Padding = new Thickness(18, 10, 18, 8),
            BorderThickness = new Thickness(0, 0, 0, 3),
            BorderBrush = selected ? Theme.Brush(Theme.LightTaupe) : Brushes.Transparent,
        });
    }

    var strip = new Border { Background = Theme.Brush(Theme.Feldgrau), Child = tabs, Padding = new Thickness(12, 0, 0, 0) };
    var footer = new DockPanel { Background = Theme.Brush(Theme.AntiFlash), Height = 34 };
    footer.Children.Add(new TextBlock { Text = QuickDaylight.Core.Disclaimer.Text, Foreground = Theme.Brush(Theme.Cadet), FontFamily = Theme.Heading, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0, 20, 0) });

    var panel = new StackPanel { Margin = new Thickness(20, 18, 20, 24) };
    panel.Children.Add(Theme.Section("Results on this level", first: true));
    foreach (var category in new[] { "Passed", "Uncertain", "Underperforming" })
    {
        panel.Children.Add(Theme.Row(Theme.Swatch(PlanView.CategoryColor(category)), Theme.Text($"{category}: {results.Values.Count(r => r.Category == category)}")));
    }

    panel.Children.Add(Theme.Section("Settings"));
    panel.Children.Add(Theme.Field("Template", new ComboBox { ItemsSource = new[] { "Early stage" }, SelectedIndex = 0 }));
    panel.Children.Add(Theme.Section("Run"));
    panel.Children.Add(Theme.Row(Theme.Primary("Run level"), Theme.Secondary("Run selected")));

    var body = new Grid();
    body.ColumnDefinitions.Add(new ColumnDefinition());
    body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(400) });
    body.Children.Add(plan);
    var side = new Border { Child = panel, BorderBrush = Theme.Brush(Theme.AntiFlash), BorderThickness = new Thickness(1, 0, 0, 0) };
    Grid.SetColumn(side, 1);
    body.Children.Add(side);

    var root = new DockPanel { Background = Brushes.White };
    DockPanel.SetDock(header, Dock.Top);
    DockPanel.SetDock(strip, Dock.Top);
    DockPanel.SetDock(footer, Dock.Bottom);
    root.Children.Add(header);
    root.Children.Add(strip);
    root.Children.Add(footer);
    root.Children.Add(body);
    root.Resources = Theme.Resources();
    return root;
}

static void Save(UIElement root, string path)
{
    var bmp = new RenderTargetBitmap(1600, 900, 96, 96, PixelFormats.Pbgra32);
    bmp.Render(root);
    var encoder = new PngBitmapEncoder();
    encoder.Frames.Add(BitmapFrame.Create(bmp));
    using var file = File.Create(path);
    encoder.Save(file);
    Console.WriteLine(path);
}
