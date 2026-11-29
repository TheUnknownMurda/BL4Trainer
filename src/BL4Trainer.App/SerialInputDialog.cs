using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BL4Trainer.App;

/// <summary>Fenêtre pour coller un ou plusieurs codes d'objets.</summary>
public sealed class SerialInputDialog : Window
{
    readonly TextBox _box;

    public IReadOnlyList<string> Lines =>
        _box.Text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();

    public SerialInputDialog()
    {
        DarkTitleBar.Apply(this);
        Title = "Coller des codes d'objets";
        Width = 660;
        Height = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = (Brush)FindResource("Bg");
        Foreground = (Brush)FindResource("Fg");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;

        var root = new DockPanel { Margin = new Thickness(18) };

        var hint = new TextBlock
        {
            Text = "Colle un ou plusieurs codes d'objets, un par ligne. Ils commencent par @U (les guillemets et « serial: » sont acceptés).",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10),
        };
        DockPanel.SetDock(hint, Dock.Top);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        var ok = new Button { Content = "Ajouter", Style = (Style)FindResource("AccentButton"), Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) => DialogResult = true;
        var cancel = new Button { Content = "Annuler", IsCancel = true };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        _box = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            VerticalContentAlignment = VerticalAlignment.Top,
            FontFamily = (FontFamily)FindResource("Mono"),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        root.Children.Add(hint);
        root.Children.Add(buttons);
        root.Children.Add(_box);
        Content = root;
        Loaded += (_, _) => _box.Focus();
    }
}
