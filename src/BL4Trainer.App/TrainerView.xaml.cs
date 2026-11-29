using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using BL4Trainer.Core.Live;

namespace BL4Trainer.App;

public partial class TrainerView : UserControl
{
    const int WM_HOTKEY = 0x0312;
    const uint MOD_NOREPEAT = 0x4000;
    const int HotkeyBase = 0xB400;

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterHotKey(nint hWnd, int id, uint modifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool UnregisterHotKey(nint hWnd, int id);

    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    readonly Dictionary<Cheat, (CheckBox Toggle, TextBlock Problem)> _rows = [];
    readonly List<int> _hotkeyIds = [];
    Trainer? _trainer;
    HwndSource? _source;
    string? _hotkeyProblem;

    public TrainerView()
    {
        InitializeComponent();
        _timer.Tick += (_, _) => RefreshStatus();
    }

    /// <summary>Démarre la boucle du trainer (au premier affichage de l'onglet).</summary>
    public void Start()
    {
        if (_trainer is not null) return;
        _trainer = new Trainer();
        BuildRows(_trainer.Cheats);
        RegisterHotkeys();
        _timer.Start();
        RefreshStatus();
    }

    /// <summary>Arrête la boucle et restaure les valeurs d'origine dans le jeu.</summary>
    public void Shutdown()
    {
        _timer.Stop();
        UnregisterHotkeys();
        _trainer?.Dispose();
        _trainer = null;
    }

    void BuildRows(IReadOnlyList<Cheat> cheats)
    {
        CheatsPanel.Children.Clear();
        _rows.Clear();
        foreach (var group in cheats.GroupBy(c => c.Category))
        {
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = group.Key, Style = (Style)FindResource("CardTitle") });
            foreach (var cheat in group) content.Children.Add(BuildRow(cheat));
            CheatsPanel.Children.Add(new Border { Style = (Style)FindResource("Card"), Child = content });
        }
    }

    FrameworkElement BuildRow(Cheat cheat)
    {
        var grid = new Grid { Margin = new Thickness(0, 2, 0, 12) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });

        var toggle = new CheckBox { Style = (Style)FindResource("Switch"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        toggle.Click += (_, _) => SetEnabled(cheat, toggle.IsChecked == true, beep: false);
        grid.Children.Add(toggle);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = cheat.Label, FontWeight = FontWeights.SemiBold });
        text.Children.Add(new TextBlock { Text = cheat.Description, Style = (Style)FindResource("Hint") });
        var problem = new TextBlock
        {
            Foreground = (Brush)FindResource("Danger"), FontSize = 12, TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed, Margin = new Thickness(0, 2, 0, 0),
        };
        text.Children.Add(problem);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        if (cheat.HasValue)
        {
            var panel = new DockPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 10, 0) };
            var label = new TextBlock
            {
                Width = 54, TextAlignment = TextAlignment.Right, Text = cheat.FormatValue(),
                Foreground = (Brush)FindResource("Accent"), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center,
            };
            DockPanel.SetDock(label, Dock.Right);
            var slider = new Slider
            {
                Minimum = cheat.Min, Maximum = cheat.Max, Value = cheat.Value,
                SmallChange = cheat.Step, LargeChange = cheat.Step * 5, TickFrequency = cheat.Step, IsSnapToTickEnabled = true,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
            };
            slider.ValueChanged += (_, e) =>
            {
                cheat.Value = e.NewValue;
                label.Text = cheat.FormatValue();
            };
            panel.Children.Add(label);
            panel.Children.Add(slider);
            Grid.SetColumn(panel, 2);
            grid.Children.Add(panel);
        }

        if (cheat.HotkeyLabel.Length > 0)
        {
            var badge = new Border
            {
                Style = (Style)FindResource("Badge"), HorizontalAlignment = HorizontalAlignment.Right,
                Child = new TextBlock { Text = cheat.HotkeyLabel, FontSize = 12, Foreground = (Brush)FindResource("Muted") },
            };
            Grid.SetColumn(badge, 3);
            grid.Children.Add(badge);
        }

        _rows[cheat] = (toggle, problem);
        return grid;
    }

    void SetEnabled(Cheat cheat, bool on, bool beep)
    {
        cheat.Enabled = on;
        if (_rows.TryGetValue(cheat, out var row)) row.Toggle.IsChecked = on;
        if (beep) Task.Run(() => { try { Console.Beep(on ? 1200 : 600, 90); } catch { } });
    }

    void RefreshStatus()
    {
        if (_trainer is null) return;
        StateText.Text = _trainer.Status;
        DetailsText.Text = _hotkeyProblem is null ? _trainer.Details : $"{_trainer.Details} {_hotkeyProblem}";
        StateDot.Fill = (Brush)FindResource(_trainer.State switch
        {
            TrainerState.InGame => "Ok",
            TrainerState.PausedCoop or TrainerState.Error => "Danger",
            TrainerState.Connecting or TrainerState.Menu => "Accent",
            _ => "Muted",
        });
        foreach (var (cheat, row) in _rows)
        {
            if (row.Toggle.IsChecked != cheat.Enabled) row.Toggle.IsChecked = cheat.Enabled;
            var problem = cheat.Enabled && _trainer.State == TrainerState.InGame ? cheat.Problem : null;
            row.Problem.Text = problem ?? "";
            row.Problem.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    // ---------------------------------------------------------------- raccourcis globaux

    void RegisterHotkeys()
    {
        if (_trainer is null || Window.GetWindow(this) is not { } window) return;
        var handle = new WindowInteropHelper(window).EnsureHandle();
        _source = HwndSource.FromHwnd(handle);
        _source?.AddHook(WndProc);
        var failed = new List<string>();
        for (int i = 0; i < _trainer.Cheats.Count; i++)
        {
            var c = _trainer.Cheats[i];
            if (c.HotkeyVk == 0) continue;
            int id = HotkeyBase + i;
            if (RegisterHotKey(handle, id, MOD_NOREPEAT, (uint)c.HotkeyVk)) _hotkeyIds.Add(id);
            else failed.Add(c.HotkeyLabel);
        }
        _hotkeyProblem = failed.Count > 0 ? $"Raccourcis déjà pris par une autre appli : {string.Join(", ", failed)}." : null;
    }

    nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg != WM_HOTKEY || _trainer is null) return 0;
        int index = (int)wParam - HotkeyBase;
        if (index >= 0 && index < _trainer.Cheats.Count)
        {
            var c = _trainer.Cheats[index];
            SetEnabled(c, !c.Enabled, beep: true);
            handled = true;
        }
        return 0;
    }

    void UnregisterHotkeys()
    {
        if (_source is null) return;
        foreach (var id in _hotkeyIds) UnregisterHotKey(_source.Handle, id);
        _hotkeyIds.Clear();
        _source.RemoveHook(WndProc);
        _source = null;
    }
}
