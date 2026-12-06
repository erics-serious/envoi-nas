using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace EnvoiNAS;

/// <summary>Petites fenêtres de question, dans le même style que l'appli.</summary>
public static class Dialogs
{
    public enum Kind { Info, Warning, Error, Question }

    /// <summary>Affiche une question ; retourne l'index du bouton choisi (ou -1 si fermé).</summary>
    public static int Ask(Window owner, Kind kind, string title, string message, string[] buttons, IEnumerable<string>? list = null,
        string[]? buttonHints = null, int defaultButton = 0)
    {
        int choice = -1;
        var win = NewWindow(owner, title);
        var root = new DockPanel { Margin = new Thickness(26, 22, 26, 22) };

        var (glyph, color) = kind switch
        {
            Kind.Warning => ("", "#B45309"),
            Kind.Error => ("", "#B91C1C"),
            Kind.Question => ("", "#2563EB"),
            _ => ("", "#2563EB"),
        };
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        header.Children.Add(Icon(glyph, 26, color, new Thickness(0, 0, 12, 0)));
        header.Children.Add(new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        var msg = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14), FontSize = 15 };
        DockPanel.SetDock(msg, Dock.Top);
        root.Children.Add(msg);

        var buttonsPanel = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        DockPanel.SetDock(buttonsPanel, Dock.Bottom);
        bool vertical = buttonHints != null;
        if (!vertical) { buttonsPanel.Orientation = Orientation.Horizontal; buttonsPanel.HorizontalAlignment = HorizontalAlignment.Right; }
        for (int i = 0; i < buttons.Length; i++)
        {
            int idx = i;
            var b = new Button
            {
                Style = (Style)Application.Current.FindResource(i == defaultButton ? "BigBtn" : "Btn"),
                Margin = vertical ? new Thickness(0, 0, 0, 8) : new Thickness(10, 0, 0, 0),
                IsDefault = i == defaultButton,
                HorizontalContentAlignment = HorizontalAlignment.Left,
            };
            if (i == defaultButton) { b.FontSize = 16; b.Padding = new Thickness(20, 10, 20, 10); }
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = buttons[i], FontWeight = FontWeights.SemiBold, Foreground = i == defaultButton ? Brushes.White : (Brush)Application.Current.FindResource("Text") });
            if (buttonHints != null && i < buttonHints.Length && !string.IsNullOrEmpty(buttonHints[i]))
                content.Children.Add(new TextBlock
                {
                    Text = buttonHints[i], FontSize = 13, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.Normal,
                    Foreground = i == defaultButton ? new SolidColorBrush(Color.FromRgb(0xDB, 0xE6, 0xFF)) : (Brush)Application.Current.FindResource("Muted"),
                });
            if (vertical) b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.Content = content;
            b.Click += (_, _) => { choice = idx; win.Close(); };
            buttonsPanel.Children.Add(b);
        }
        root.Children.Add(buttonsPanel);

        if (list != null)
        {
            var box = new TextBox
            {
                Text = string.Join(Environment.NewLine, list),
                IsReadOnly = true, FontSize = 13, TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                MinHeight = 80, MaxHeight = 240, Margin = new Thickness(0, 0, 0, 14), Padding = new Thickness(6),
                BorderBrush = (Brush)Application.Current.FindResource("Line"),
            };
            root.Children.Add(box);
        }
        else root.Children.Add(new Border());

        win.Content = root;
        win.ShowDialog();
        return choice;
    }

    public static void Info(Window owner, string title, string message) => Ask(owner, Kind.Info, title, message, ["OK"]);
    public static void Error(Window owner, string title, string message) => Ask(owner, Kind.Error, title, message, ["OK"]);

    /// <summary>Demande un nom (nouveau dossier). Retourne null si annulé.</summary>
    public static string? AskText(Window owner, string title, string label, string initial, Func<string, string?> validate)
    {
        string? result = null;
        var win = NewWindow(owner, title);
        var root = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
        root.Children.Add(new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
        root.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 6) });
        var tb = new TextBox { Text = initial, FontSize = 16, Padding = new Thickness(8, 6, 8, 6), BorderBrush = (Brush)Application.Current.FindResource("Line") };
        root.Children.Add(tb);
        var err = new TextBlock { Foreground = (Brush)Application.Current.FindResource("Bad"), Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        root.Children.Add(err);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var cancel = new Button { Content = "Annuler", Style = (Style)Application.Current.FindResource("Btn"), IsCancel = true };
        var ok = new Button { Style = (Style)Application.Current.FindResource("BigBtn"), Margin = new Thickness(10, 0, 0, 0), IsDefault = true, FontSize = 16, Padding = new Thickness(22, 9, 22, 9),
            Content = new TextBlock { Text = "Créer", Foreground = Brushes.White } };
        ok.Click += (_, _) =>
        {
            var problem = validate(tb.Text.Trim());
            if (problem != null) { err.Text = problem; err.Visibility = Visibility.Visible; return; }
            result = tb.Text.Trim();
            win.Close();
        };
        cancel.Click += (_, _) => win.Close();
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        root.Children.Add(buttons);
        win.Content = root;
        win.Loaded += (_, _) => { tb.Focus(); tb.SelectAll(); };
        win.ShowDialog();
        return result;
    }

    private static Window NewWindow(Window owner, string title) => new()
    {
        Title = title,
        Owner = owner,
        Width = 560,
        SizeToContent = SizeToContent.Height,
        ResizeMode = ResizeMode.NoResize,
        WindowStartupLocation = WindowStartupLocation.CenterOwner,
        ShowInTaskbar = false,
        FontFamily = new FontFamily("Segoe UI"),
        FontSize = 15,
        Background = Brushes.White,
        UseLayoutRounding = true,
    };

    private static TextBlock Icon(string glyph, double size, string color, Thickness margin) => new()
    {
        Text = glyph,
        FontFamily = (FontFamily)Application.Current.FindResource("Icons"),
        FontSize = size,
        Foreground = (Brush)new BrushConverter().ConvertFromString(color)!,
        Margin = margin,
        VerticalAlignment = VerticalAlignment.Center,
    };
}
