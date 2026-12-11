using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Autodesk.Revit.UI;
using QuickDaylight.Core;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using TextBox = System.Windows.Controls.TextBox;

namespace QuickDaylight.Revit.Ui;

/// <summary>Small code-only WPF dialogs owned by the Revit main window.</summary>
internal static class WindowHelper
{
    public static Window Create(UIApplication uiapp, string title, double width, double height)
    {
        var w = new Window
        {
            Title = title,
            Width = width,
            Height = height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 13,
        };
        new WindowInteropHelper(w).Owner = uiapp.MainWindowHandle;
        return w;
    }

    public static Button Button(string text, bool primary = false) => new()
    {
        Content = text,
        Padding = new Thickness(14, 4, 14, 4),
        Margin = new Thickness(8, 0, 0, 0),
        MinWidth = 80,
        IsDefault = primary,
        FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal,
    };
}

/// <summary>Pick one item from a list.</summary>
internal static class PickWindow
{
    /// <returns>Selected index, or -1 if cancelled.</returns>
    public static int Pick(UIApplication uiapp, string title, string prompt, IReadOnlyList<string> items)
    {
        var w = WindowHelper.Create(uiapp, title, 520, 360);
        var list = new ListBox { ItemsSource = items, SelectedIndex = 0, Margin = new Thickness(0, 8, 0, 8) };
        var ok = WindowHelper.Button("OK", primary: true);
        var cancel = WindowHelper.Button("Cancel");
        cancel.IsCancel = true;
        ok.Click += (_, _) => w.DialogResult = true;
        list.MouseDoubleClick += (_, _) => w.DialogResult = true;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var root = new DockPanel { Margin = new Thickness(12) };
        var label = new TextBlock { Text = prompt, TextWrapping = TextWrapping.Wrap };
        DockPanel.SetDock(label, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(label);
        root.Children.Add(buttons);
        root.Children.Add(list);
        w.Content = root;

        return w.ShowDialog() == true ? list.SelectedIndex : -1;
    }
}

/// <summary>A scrollable text report with optional extra action buttons.</summary>
internal static class ReportWindow
{
    /// <param name="actions">Extra buttons (label, action). The action runs after the window closes.</param>
    /// <returns>Index of the action chosen, or -1 for Close.</returns>
    public static int Show(UIApplication uiapp, string title, string heading, string text, params string[] actions) =>
        Show(uiapp, title, heading, text, null, actions);

    /// <param name="textFile">If given, an "Open as text" button opens this file (e.g. the run's report.txt).</param>
    public static int Show(UIApplication uiapp, string title, string heading, string text, string? textFile, params string[] actions)
    {
        var w = WindowHelper.Create(uiapp, title, 820, 640);
        var chosen = -1;

        var head = new TextBlock { Text = heading, FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        var box = new TextBox
        {
            Text = text,
            IsReadOnly = true,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            TextWrapping = TextWrapping.NoWrap,
        };
        var footer = new TextBlock { Text = Disclaimer.GeneralText, Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        for (var i = 0; i < actions.Length; i++)
        {
            var index = i;
            var b = WindowHelper.Button(actions[i], primary: i == 0);
            b.Click += (_, _) =>
            {
                chosen = index;
                w.Close();
            };
            buttons.Children.Add(b);
        }

        var copy = WindowHelper.Button("Copy");
        copy.Click += (_, _) =>
        {
            // The clipboard can be held by another program for a moment; retry, then say so instead of failing silently.
            for (var attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    Clipboard.SetDataObject(heading + Environment.NewLine + Environment.NewLine + text, true);
                    copy.Content = "Copied ✓";
                    return;
                }
                catch (System.Runtime.InteropServices.ExternalException)
                {
                    System.Threading.Thread.Sleep(100);
                }
            }

            MessageBox.Show(w, "The clipboard is busy (another program is using it). Use \"Open as text\" or select the text and press Ctrl+C.", "Early Stage Daylight");
        };
        if (textFile is not null)
        {
            var open = WindowHelper.Button("Open as text");
            open.Click += (_, _) =>
            {
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(textFile) { UseShellExecute = true });
                }
                catch (System.ComponentModel.Win32Exception ex)
                {
                    MessageBox.Show(w, $"Could not open {textFile}: {ex.Message}", "Early Stage Daylight");
                }
            };
            buttons.Children.Add(open);
        }

        var close = WindowHelper.Button("Close");
        close.IsCancel = true;
        close.Click += (_, _) => w.Close();
        buttons.Children.Add(copy);
        buttons.Children.Add(close);

        var bottom = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Right);
        bottom.Children.Add(buttons);
        bottom.Children.Add(footer);

        var root = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(bottom);
        root.Children.Add(box);
        w.Content = root;
        w.ShowDialog();
        return chosen;
    }
}
