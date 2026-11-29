using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BL4Trainer.Core;
using BL4Trainer.Core.Live;

namespace BL4Trainer.App;

public sealed class WeaponEntry
{
    public static readonly Brush[] RarityBrushes =
    [
        Freeze(Color.FromRgb(0x5C, 0x65, 0x78)),   // inconnu / non-arme
        Freeze(Color.FromRgb(0xB8, 0xBC, 0xC6)),   // commune
        Freeze(Color.FromRgb(0x3F, 0xD0, 0x8A)),   // peu commune
        Freeze(Color.FromRgb(0x4A, 0xA3, 0xFF)),   // rare
        Freeze(Color.FromRgb(0xB3, 0x6B, 0xFF)),   // épique
        Freeze(Color.FromRgb(0xFF, 0x9F, 0x1C)),   // légendaire
        Freeze(Color.FromRgb(0x5E, 0xEA, 0xD4)),   // perle
    ];

    static Brush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public static Brush BrushFor(int rarity) => RarityBrushes[Math.Clamp(rarity, 0, RarityBrushes.Length - 1)];

    public required CatalogType Type { get; init; }
    public required CatalogComp Comp { get; init; }

    public int Rarity => Comp.RarityLevel;
    public string Title => Comp.Unique.Length > 0 ? Bl4Names.Title(Comp.Unique) : $"{Type.WeaponClass} {Type.Manufacturer}";
    public string Subtitle => $"{Type.Manufacturer} · {Type.WeaponClass} · {Bl4Names.Rarity(Rarity)}" + (Rarity == 6 ? " (expérimental)" : "");
    public Brush RarityBrush => BrushFor(Rarity);
    public string Search => $"{Title} {Subtitle} {Type.Name} {Comp.ShortName}".ToLowerInvariant();
}

/// <summary>Armurerie : choix d'une arme dans le catalogue du jeu, génération et ajout direct.</summary>
public sealed class ArmoryView : UserControl
{
    readonly ListBox _list = new();
    readonly TextBox _search = new(), _level = new() { Text = "50" }, _quantity = new() { Text = "1" }, _code = new();
    readonly TextBlock _title = new(), _subtitle = new(), _parts = new(), _status = new(), _count = new();
    readonly Border _rarityBar = new() { Height = 5, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 4, 0, 14) };
    readonly Button _add = new(), _update = new();
    string _manufacturer = "", _class = "", _element = "", _target = "sac à dos";
    int _rarity;
    List<WeaponEntry> _all = [];
    WeaponCatalog? _catalog;

    /// <summary>Codes générés à ajouter à la sauvegarde courante.</summary>
    public event Action<IReadOnlyList<string>>? AddRequested;
    /// <summary>Catalogue remplacé après une extraction depuis le jeu.</summary>
    public event Action<WeaponCatalog>? CatalogUpdated;

    public ArmoryView()
    {
        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(380) });
        root.Children.Add(BuildLeft());
        var right = BuildRight();
        Grid.SetColumn(right, 2);
        root.Children.Add(right);
        Content = root;
    }

    public WeaponCatalog? Catalog
    {
        get => _catalog;
        set { _catalog = value; LoadEntries(); }
    }

    public void Configure(int defaultLevel, string target, bool enabled)
    {
        _level.Text = Math.Clamp(defaultLevel, 1, Leveling.MaxLevel).ToString(CultureInfo.InvariantCulture);
        _target = target;
        _add.IsEnabled = enabled && _list.SelectedItem is not null;
        _add.Tag = enabled;
        UpdateAddLabel();
        Preview();
    }

    public void FocusSearch() => _search.Focus();

    // ---------------------------------------------------------------- liste

    FrameworkElement BuildLeft()
    {
        var panel = new DockPanel();
        var filters = new StackPanel();
        DockPanel.SetDock(filters, Dock.Top);
        filters.Children.Add(ChipRow("Fabricant", "manu",
            ["Tous", "Daedalus", "Jakobs", "Maliwan", "Order", "Ripper", "Tediore", "Torgue", "Vladof"],
            v => { _manufacturer = v == "Tous" ? "" : v; Refilter(); }));
        filters.Children.Add(ChipRow("Type", "class",
            ["Tous", "Pistolet", "Mitraillette", "Fusil d'assaut", "Fusil à pompe", "Fusil de précision", "Arme lourde"],
            v => { _class = v == "Tous" ? "" : v; Refilter(); }));
        filters.Children.Add(ChipRow("Rareté", "rarity",
            ["Toutes", "Commune", "Peu commune", "Rare", "Épique", "Légendaire", "Perle"],
            v => { _rarity = v == "Toutes" ? 0 : Enumerable.Range(1, 6).First(r => Bl4Names.Rarity(r) == v); Refilter(); }));

        var searchRow = new DockPanel { Margin = new Thickness(0, 6, 0, 12) };
        _count.VerticalAlignment = VerticalAlignment.Center;
        _count.Foreground = (Brush)FindResource("Muted");
        _count.Margin = new Thickness(12, 0, 0, 0);
        DockPanel.SetDock(_count, Dock.Right);
        searchRow.Children.Add(_count);
        var searchBox = new Grid();
        _search.Padding = new Thickness(34, 8, 10, 8);
        _search.ToolTip = "Rechercher une arme (nom, fabricant, type…)";
        _search.TextChanged += (_, _) => Refilter();
        searchBox.Children.Add(_search);
        searchBox.Children.Add(new TextBlock
        {
            Text = "", Style = (Style)FindResource("Icon"), Foreground = (Brush)FindResource("Faint"),
            Margin = new Thickness(12, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false,
        });
        searchRow.Children.Add(searchBox);
        filters.Children.Add(searchRow);
        panel.Children.Add(filters);

        var footer = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        _update.Content = "Mettre à jour depuis le jeu";
        _update.ToolTip = "Après une mise à jour du jeu : jeu lancé, en partie, une arme en main.";
        _update.Click += async (_, _) => await UpdateCatalogAsync();
        DockPanel.SetDock(_update, Dock.Right);
        footer.Children.Add(_update);
        _status.Style = (Style)FindResource("Hint");
        _status.VerticalAlignment = VerticalAlignment.Center;
        footer.Children.Add(_status);
        panel.Children.Add(footer);

        _list.Style = (Style)FindResource("SaveList");
        _list.ItemContainerStyle = (Style)FindResource("SaveListItem");
        _list.ItemTemplate = (DataTemplate)FindResource("WeaponEntryTemplate");
        VirtualizingPanel.SetIsVirtualizing(_list, true);
        _list.SelectionChanged += (_, _) => Preview();
        _list.MouseDoubleClick += (_, _) => Add();
        panel.Children.Add(_list);
        return panel;
    }

    FrameworkElement ChipRow(string label, string group, string[] values, Action<string> onPick)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
        var text = new TextBlock
        {
            Text = label.ToUpperInvariant(), Width = 78, Margin = new Thickness(0, 6, 0, 0),
            FontFamily = (FontFamily)FindResource("Display"), FontSize = 11, FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("Faint"), VerticalAlignment = VerticalAlignment.Top,
        };
        DockPanel.SetDock(text, Dock.Left);
        row.Children.Add(text);
        var wrap = new WrapPanel();
        for (int i = 0; i < values.Length; i++)
        {
            string v = values[i];
            var chip = new RadioButton { Content = v, GroupName = group, Style = (Style)FindResource("Chip"), IsChecked = i == 0 };
            chip.Checked += (_, _) => onPick(v);
            wrap.Children.Add(chip);
        }
        row.Children.Add(wrap);
        return row;
    }

    // ---------------------------------------------------------------- détails

    FrameworkElement BuildRight()
    {
        var content = new StackPanel();
        _title.FontFamily = (FontFamily)FindResource("Display");
        _title.FontStretch = FontStretches.Condensed;
        _title.FontSize = 30;
        _title.FontWeight = FontWeights.Bold;
        _title.TextWrapping = TextWrapping.Wrap;
        _subtitle.Foreground = (Brush)FindResource("Muted");
        content.Children.Add(_title);
        content.Children.Add(_subtitle);
        content.Children.Add(_rarityBar);

        content.Children.Add(Labeled("Niveau", _level));
        _level.LostKeyboardFocus += (_, _) => Preview();
        content.Children.Add(Labeled("Quantité", _quantity));

        content.Children.Add(Section("Élément"));
        var elements = new WrapPanel();
        foreach (var (label, part) in new[] { ("Aucun", ""), ("Corrosif", "part_corrosive"), ("Cryo", "part_cryo"),
                                             ("Incendiaire", "part_fire"), ("Radiation", "part_radiation"), ("Électrique", "part_shock") })
        {
            var chip = new RadioButton { Content = label, GroupName = "element", Style = (Style)FindResource("Chip"), IsChecked = part.Length == 0 };
            chip.Checked += (_, _) => { _element = part; Preview(); };
            elements.Children.Add(chip);
        }
        content.Children.Add(elements);

        content.Children.Add(Section("Pièces"));
        _parts.FontFamily = (FontFamily)FindResource("Mono");
        _parts.FontSize = 11;
        _parts.TextWrapping = TextWrapping.Wrap;
        _parts.Foreground = (Brush)FindResource("Muted");
        content.Children.Add(_parts);

        content.Children.Add(Section("Code de l'objet"));
        _code.IsReadOnly = true;
        _code.FontFamily = (FontFamily)FindResource("Mono");
        _code.FontSize = 11;
        _code.TextWrapping = TextWrapping.Wrap;
        content.Children.Add(_code);

        _add.Style = (Style)FindResource("AccentButton");
        _add.Padding = new Thickness(18, 10, 18, 10);
        _add.Margin = new Thickness(0, 18, 0, 0);
        _add.HorizontalAlignment = HorizontalAlignment.Stretch;
        _add.Click += (_, _) => Add();
        content.Children.Add(_add);
        UpdateAddLabel();

        content.Children.Add(new TextBlock
        {
            Style = (Style)FindResource("Hint"), Margin = new Thickness(0, 12, 0, 0),
            Text = "Construite comme le jeu le fait : pièce unique de la légendaire, accessoires selon la rareté. " +
                   "Double-clic dans la liste pour ajouter. Pense à enregistrer ensuite (Ctrl+S).",
        });

        return new Border
        {
            Style = (Style)FindResource("Card"),
            Margin = new Thickness(0),
            Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = content },
        };
    }

    TextBlock Section(string text) => new()
    {
        Text = text.ToUpperInvariant(), FontFamily = (FontFamily)FindResource("Display"), FontSize = 11, FontWeight = FontWeights.SemiBold,
        Foreground = (Brush)FindResource("Faint"), Margin = new Thickness(0, 12, 0, 6),
    };

    FrameworkElement Labeled(string label, TextBox box)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var text = new TextBlock { Text = label, Width = 80, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("Muted") };
        DockPanel.SetDock(text, Dock.Left);
        row.Children.Add(text);
        row.Children.Add(box);
        return row;
    }

    void UpdateAddLabel() =>
        _add.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                new TextBlock { Text = "", Style = (Style)FindResource("Icon"), Margin = new Thickness(0, 0, 8, 0) },
                new TextBlock { Text = $"Ajouter : {_target}", VerticalAlignment = VerticalAlignment.Center },
            },
        };

    // ---------------------------------------------------------------- données

    void LoadEntries()
    {
        _all = _catalog?.Types
            .SelectMany(t => t.Comps.Where(c => c.RarityLevel > 0).Select(c => new WeaponEntry { Type = t, Comp = c }))
            .OrderByDescending(e => e.Comp.Unique.Length > 0)
            .ThenByDescending(e => e.Rarity)
            .ThenBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList() ?? [];
        _status.Text = _catalog is null ? "Catalogue introuvable."
            : $"Catalogue du jeu : build {_catalog.GameBuild}, extrait le {_catalog.ExtractedUtc.ToLocalTime():d}";
        Refilter();
    }

    void Refilter()
    {
        var q = _search.Text.Trim().ToLowerInvariant();
        var items = _all.Where(e =>
                (_manufacturer.Length == 0 || e.Type.Manufacturer == _manufacturer) &&
                (_class.Length == 0 || e.Type.WeaponClass == _class) &&
                (_rarity == 0 || e.Rarity == _rarity) &&
                (q.Length == 0 || q.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(e.Search.Contains)))
            .ToList();
        var selected = _list.SelectedItem;
        _list.ItemsSource = items;
        _list.SelectedItem = items.Contains(selected) ? selected : items.FirstOrDefault();
        _count.Text = $"{items.Count} arme(s)";
        Preview();
    }

    int Level => int.TryParse(_level.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) ? Math.Clamp(l, 1, Leveling.MaxLevel) : 1;
    int Quantity => int.TryParse(_quantity.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var q) ? Math.Clamp(q, 1, 20) : 1;

    GeneratedWeapon? Generate(WeaponEntry e, int seed) =>
        _catalog is null ? null : WeaponGenerator.Generate(_catalog, e.Type, e.Comp, Level, _element.Length == 0 ? null : _element, seed);

    void Preview()
    {
        if (_list.SelectedItem is not WeaponEntry e)
        {
            _title.Text = "Aucune arme";
            _subtitle.Text = "Change les filtres ou la recherche.";
            _rarityBar.Background = WeaponEntry.BrushFor(0);
            _parts.Text = _code.Text = "";
            _add.IsEnabled = false;
            return;
        }
        _add.IsEnabled = _add.Tag is not false;
        _title.Text = e.Title;
        _subtitle.Text = e.Subtitle;
        _rarityBar.Background = e.RarityBrush;
        var w = Generate(e, 1234);
        _parts.Text = w is null ? "" : string.Join("\n", w.PartNames);
        _code.Text = w?.Serial ?? "";
    }

    void Add()
    {
        if (_list.SelectedItem is not WeaponEntry e || !_add.IsEnabled) return;
        var serials = new List<string>();
        for (int i = 0; i < Quantity; i++)
            if (Generate(e, Random.Shared.Next(1, 4096)) is { } w) serials.Add(w.Serial);
        if (serials.Count > 0) AddRequested?.Invoke(serials);
    }

    async Task UpdateCatalogAsync()
    {
        _update.IsEnabled = false;
        _status.Text = "Extraction depuis le jeu… (quelques secondes)";
        try
        {
            var catalog = await Task.Run(() =>
            {
                using var session = LiveSession.Attach();
                var c = CatalogExtractor.Extract(session);
                c.Save();
                return c;
            });
            Catalog = catalog;
            CatalogUpdated?.Invoke(catalog);
            _status.Text = $"Catalogue mis à jour : {catalog.Types.Count} types, {catalog.Types.Sum(t => t.Comps.Count)} raretés (build {catalog.GameBuild}).";
        }
        catch (Exception ex)
        {
            _status.Text = "Extraction impossible : " + ex.Message;
        }
        finally { _update.IsEnabled = true; }
    }
}
