using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Navigation;
using System.Windows.Threading;
using BL4Trainer.Core;
using Microsoft.Win32;

namespace BL4Trainer.App;

public sealed class SaveListEntry
{
    public required SaveEntry Entry { get; init; }
    public required string Title { get; init; }
    public required string Subtitle { get; init; }
    public int Level { get; init; }
}

public sealed class ItemRow
{
    public required string Slot { get; init; }
    public required string State { get; init; }
    public required string Serial { get; init; }
    public required bool Equipped { get; init; }
    public string Name { get; init; } = "";
    public string LevelText { get; init; } = "";
    public Brush RarityBrush { get; init; } = Brushes.Gray;
    public string Search => $"{Name} {Slot} {Serial} {State}".ToLowerInvariant();
}

public sealed class BackupEntry
{
    public required string Path { get; init; }
    public required DateTime When { get; init; }
    public required string Title { get; init; }
    public required string Subtitle { get; init; }
    public required string Size { get; init; }
}

sealed class NumberField
{
    public required string Path { get; init; }
    public required TextBox Box { get; init; }
    public long Min { get; init; }
    public long Max { get; init; }
    /// <summary>Remplace l'écriture par défaut (ex. le niveau, qui ajuste aussi l'XP).</summary>
    public Action<long>? OnCommit { get; init; }
}

enum ToastKind { Info, Success, Error }

public partial class MainWindow : Window
{
    public static readonly RoutedCommand SaveCommand = new();

    const long MoneyMax = 2_000_000_000;   // marge sous int32 pour éviter un dépassement en ramassant de l'argent
    static readonly UTF8Encoding Utf8 = new(false);
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    readonly List<NumberField> _fields = [];
    readonly ObservableCollection<ItemRow> _items = [];
    readonly ICollectionView _itemsView;
    List<SaveListEntry> _entries = [];
    Bl4Save? _save;
    WeaponCatalog? _catalog = WeaponCatalog.Load();
    TextBox _xpBox = null!, _skillBox = null!;
    bool _gameRunning, _suppressSelection, _yamlPending, _settingYaml;
    string _page = "Home";

    public MainWindow()
    {
        InitializeComponent();
        DarkTitleBar.Apply(this);
        if (typeof(MainWindow).Assembly.GetName().Version is { } v) VersionRun.Text = $"v{v.Major}.{v.Minor}.{v.Build}";
        _itemsView = CollectionViewSource.GetDefaultView(_items);
        _itemsView.Filter = o => o is ItemRow r && (InvSearch.Text.Length == 0 ||
            InvSearch.Text.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).All(r.Search.Contains));
        ItemsGrid.ItemsSource = _itemsView;
        BuildCharacterPanel();
        BuildProfilePanel();
        Armory.Catalog = _catalog;
        Armory.AddRequested += serials => { AddSerials([.. serials]); };
        Armory.CatalogUpdated += c => { _catalog = c; RefreshItems(); Toast("Catalogue des armes mis à jour depuis le jeu."); };
        _timer.Tick += (_, _) => UpdateGameStatus();
        Loaded += (_, _) =>
        {
            UpdateGameStatus();
            _timer.Start();
            RefreshSaveList();
            // Le personnage joué le plus récemment.
            var latest = _entries.Where(e => !e.Entry.IsProfile)
                .OrderByDescending(e => File.GetLastWriteTimeUtc(e.Entry.FilePath)).FirstOrDefault();
            if (latest is not null) LoadSave(latest.Entry);
            NavHome.IsChecked = true;
        };
        Closing += OnClosing;
    }

    void ProjectLink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); } catch { }
        e.Handled = true;
    }

    // ================================================================ navigation

    void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string page }) ShowPage(page);
    }

    void ShowPage(string page)
    {
        if (PageHome is null || EmptyState is null) return;   // pendant InitializeComponent
        _page = page;
        bool needsSave = page is "Home" or "Character" or "Inventory" or "Armory" or "Profile" or "Advanced";
        bool show = !needsSave || _save is not null;
        static Visibility V(bool b) => b ? Visibility.Visible : Visibility.Collapsed;

        PageHome.Visibility = V(show && page == "Home");
        PageCharacter.Visibility = V(show && page == "Character");
        PageInventory.Visibility = V(show && page == "Inventory");
        PageArmory.Visibility = V(show && page == "Armory");
        PageProfile.Visibility = V(show && page == "Profile");
        PageAdvanced.Visibility = V(show && page == "Advanced");
        TrainerPanel.Visibility = V(page == "Trainer");
        PageBackups.Visibility = V(page == "Backups");
        EmptyState.Visibility = V(!show);

        switch (page)
        {
            case "Home": RefreshHome(); break;
            case "Trainer": TrainerPanel.Start(); break;
            case "Backups": RefreshBackups(); break;
            case "Armory": ConfigureArmory(); Armory.FocusSearch(); break;
            case "Advanced" when _save is not null && !_yamlPending: LoadYamlText(); break;
        }
    }

    void Go(RadioButton nav) => nav.IsChecked = true;

    void UpdateNavAvailability()
    {
        bool character = _save?.Kind == SaveKind.Character;
        bool profile = _save?.Kind == SaveKind.Profile;
        NavCharacter.IsEnabled = character;
        NavProfile.IsEnabled = profile;
        NavInventoryText.Text = profile ? "Banque" : "Inventaire";
        InvTitle.Text = profile ? "Banque" : "Inventaire";
        SendBankButton.Visibility = character ? Visibility.Visible : Visibility.Collapsed;
        LostLootButton.Visibility = character ? Visibility.Visible : Visibility.Collapsed;
        if ((_page == "Character" && !character) || (_page == "Profile" && !profile)) Go(NavHome);
    }

    // ================================================================ formulaires (personnage, profil)

    void BuildCharacterPanel()
    {
        var progression = AddCard(CharPanel, "Progression");
        AddNumberRow(progression, "Niveau", Fields.Level, 1, Leveling.MaxLevel, maxButton: true,
            onCommit: v => Fields.SetLevel(_save!.Doc, (int)v));
        _xpBox = AddReadOnlyRow(progression, "Expérience");
        _skillBox = AddReadOnlyRow(progression, "Points de compétence");
        progression.Children.Add(Hint(
            $"Changer le niveau ajuste l'XP et les points de compétence (niveau − 1), comme le jeu les calcule. " +
            $"Niveau max : {Leveling.MaxLevel}. Baisser le niveau peut réinitialiser ton arbre de compétences."));

        var money = AddCard(CharPanel, "Monnaies");
        AddNumberRow(money, "Argent", Fields.Cash, 0, MoneyMax, maxButton: true);
        AddNumberRow(money, "Éridium", Fields.Eridium, 0, MoneyMax, maxButton: true);

        var ammo = AddCard(CharPanel, "Munitions");
        var grid = new UniformGrid { Columns = 2 };
        ammo.Children.Add(grid);
        foreach (var (key, label) in Fields.Ammo)
            AddNumberRow(grid, label, $"{Fields.AmmoRoot}/{key}", 0, 99_999);
        var fill = new Button { Content = "Tout remplir (9 999)", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
        fill.Click += (_, _) => { FillAmmo(); Toast("Munitions remplies."); };
        ammo.Children.Add(fill);
        ammo.Children.Add(Hint("Le jeu peut ramener chaque munition à la capacité de tes SDU au chargement."));
    }

    void BuildProfilePanel()
    {
        var cards = AddCard(ProfilePanel, "Cartes de coffre (Vault Cards)");
        foreach (var (key, label) in Fields.VaultTokens)
            AddNumberRow(cards, label, $"{Fields.VaultCurrencies}/{key}", 0, 999_999, maxButton: true);
        cards.Children.Add(Hint("Jetons des cartes de coffre, partagés par tous tes personnages. Une carte payante que tu n'as pas ne sera pas débloquée pour autant."));
    }

    StackPanel AddCard(Panel parent, string title)
    {
        var content = new StackPanel();
        content.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("CardTitle") });
        parent.Children.Add(new Border { Style = (Style)FindResource("Card"), Child = content });
        return content;
    }

    TextBlock Hint(string text) => new() { Text = text, Style = (Style)FindResource("Hint"), Margin = new Thickness(0, 4, 0, 0) };

    static Grid Row(string label, out TextBox box)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 14, 10) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        box = new TextBox { MinWidth = 110 };
        Grid.SetColumn(box, 1);
        row.Children.Add(box);
        return row;
    }

    void AddNumberRow(Panel parent, string label, string path, long min, long max, bool maxButton = false, Action<long>? onCommit = null)
    {
        var row = Row(label, out var box);
        var field = new NumberField { Path = path, Box = box, Min = min, Max = max, OnCommit = onCommit };
        _fields.Add(field);
        box.LostKeyboardFocus += (_, _) => Commit(field);
        box.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            Commit(field);
            box.SelectAll();
        };
        if (maxButton)
        {
            var b = new Button { Content = "Max", Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(14, 6, 14, 6) };
            b.Click += (_, _) => { box.Text = max.ToString(Inv); Commit(field); };
            Grid.SetColumn(b, 2);
            row.Children.Add(b);
        }
        parent.Children.Add(row);
    }

    TextBox AddReadOnlyRow(Panel parent, string label)
    {
        var row = Row(label, out var box);
        box.IsReadOnly = true;
        parent.Children.Add(row);
        return box;
    }

    void Commit(NumberField f)
    {
        if (_save is null) return;
        var current = _save.Doc.GetString(f.Path);
        var raw = new string(f.Box.Text.Where(c => !char.IsWhiteSpace(c)).ToArray());
        if (raw.Length == 0 || raw == current) { f.Box.Text = current ?? ""; return; }

        if (!long.TryParse(raw, NumberStyles.Integer, Inv, out var v) || v < f.Min || v > f.Max)
        {
            Toast($"Valeur invalide : entre {f.Min:N0} et {f.Max:N0}.", ToastKind.Error);
            f.Box.Text = current ?? "";
            return;
        }
        try
        {
            if (f.OnCommit is not null) f.OnCommit(v);
            else _save.Doc.Set(f.Path, v.ToString(Inv));
        }
        catch (Exception ex) { Toast("Modification impossible : " + ex.Message, ToastKind.Error); }
        AfterChange();
    }

    void FillAmmo()
    {
        if (_save is null) return;
        foreach (var (key, _) in Fields.Ammo)
        {
            var path = $"{Fields.AmmoRoot}/{key}";
            if (_save.Doc.Find(path) is not null) _save.Doc.Set(path, "9999");
        }
        AfterChange();
    }

    void RefreshFields()
    {
        if (_save is null) return;
        foreach (var f in _fields) f.Box.Text = _save.Doc.GetString(f.Path) ?? "";
        if (_save.Kind == SaveKind.Character)
        {
            _xpBox.Text = (_save.Doc.GetLong(Fields.Xp) ?? 0).ToString("N0");
            _skillBox.Text = _save.Doc.GetString(Fields.SkillPoints) ?? "—";
        }
    }

    /// <summary>Après toute modification en mémoire : rafraîchit les vues et le bouton d'enregistrement.</summary>
    void AfterChange()
    {
        RefreshFields();
        RefreshItems();
        if (_page == "Home") RefreshHome();
        UpdateSaveButton();
    }

    // ================================================================ accueil

    void RefreshHome()
    {
        if (_save is null) return;
        StatsGrid.Children.Clear();
        QuickActions.Children.Clear();
        var doc = _save.Doc;
        if (_save.Kind == SaveKind.Character)
        {
            int level = _save.Level;
            long xp = doc.GetLong(Fields.Xp) ?? 0, lo = Leveling.MinXpForLevel(level), hi = Leveling.MinXpForLevel(level + 1);
            HeroKicker.Text = "PERSONNAGE";
            HeroName.Text = _save.CharacterName;
            HeroSub.Text = $"{Bl4Names.Character(_save.ClassName)} · {Bl4Names.Difficulty(doc.GetString(Fields.Difficulty) ?? "")} · {Path.GetFileName(_save.FilePath)}";
            XpRow.Visibility = Visibility.Visible;
            HeroLevel.Text = $"NIV. {level}";
            XpBar.Value = level >= Leveling.MaxLevel ? 1 : Math.Clamp((double)(xp - lo) / Math.Max(1, hi - lo), 0, 1);
            XpText.Text = level >= Leveling.MaxLevel ? "Niveau max" : $"{xp:N0} / {hi:N0} XP";

            double seconds = double.TryParse(doc.GetString(Fields.Playtime), NumberStyles.Float, Inv, out var s) ? s : 0;
            AddStat("ARGENT", $"{doc.GetLong(Fields.Cash) ?? 0:N0} $");
            AddStat("ÉRIDIUM", $"{doc.GetLong(Fields.Eridium) ?? 0:N0}");
            AddStat("TEMPS DE JEU", $"{(int)(seconds / 3600)} h {(int)(seconds % 3600 / 60):00}");
            AddStat("ENNEMIS TUÉS", $"{doc.GetLong(Fields.Kills) ?? 0:N0}");

            int lost = Inventory.LostLootSerials(doc).Count;
            AddTile("▲", false, "Niveau max", $"Passe au niveau {Leveling.MaxLevel}", () =>
            {
                Fields.SetLevel(doc, Leveling.MaxLevel);
                AfterChange();
                Toast($"Niveau {Leveling.MaxLevel} appliqué (XP et points de compétence ajustés).");
            });
            AddTile("$", false, "Argent max", "2 000 000 000 $", () => { doc.Set(Fields.Cash, MoneyMax.ToString(Inv)); AfterChange(); Toast("Argent au maximum."); });
            AddTile("◆", false, "Éridium max", "2 000 000 000", () => { doc.Set(Fields.Eridium, MoneyMax.ToString(Inv)); AfterChange(); Toast("Éridium au maximum."); });
            AddTile("", true, "Munitions pleines", "9 999 de chaque type", () => { FillAmmo(); Toast("Munitions remplies."); });
            AddTile("", true, "Objets au niveau", $"Monte l'équipement au niveau {level}", () => LevelItems(useSelection: false));
            AddTile("", true, lost > 0 ? $"Objets perdus ({lost})" : "Objets perdus", lost > 0 ? "Les ramener dans le sac" : "Machine vide",
                RecoverLostLoot, lost > 0);
            AddTile("", true, "Armurerie", "Toutes les armes du jeu", () => Go(NavArmory));
            AddTile("", true, "Trainer en direct", "Mode dieu, munitions, vitesse…", () => Go(NavTrainer));
        }
        else
        {
            HeroKicker.Text = "PROFIL DU COMPTE";
            HeroName.Text = "Banque & cartes";
            HeroSub.Text = $"Partagé par tous tes personnages · {Path.GetFileName(_save.FilePath)}";
            XpRow.Visibility = Visibility.Collapsed;
            AddStat("OBJETS EN BANQUE", $"{Inventory.List(doc, SaveKind.Profile).Count}");
            foreach (var (key, label) in Fields.VaultTokens.Take(3))
                AddStat(label.ToUpperInvariant(), $"{doc.GetLong($"{Fields.VaultCurrencies}/{key}") ?? 0:N0}");
            AddTile("◆", false, "Jetons max", "Toutes les cartes de coffre", () =>
            {
                foreach (var (key, _) in Fields.VaultTokens) doc.Set($"{Fields.VaultCurrencies}/{key}", "999999");
                AfterChange();
                Toast("Jetons des cartes de coffre au maximum.");
            });
            AddTile("", true, "Armurerie", "Ajouter des armes à la banque", () => Go(NavArmory));
            AddTile("", true, "Voir la banque", "Objets partagés", () => Go(NavInventory));
            AddTile("", true, "Trainer en direct", "Mode dieu, munitions, vitesse…", () => Go(NavTrainer));
        }
    }

    void AddStat(string label, string value)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = label, Style = (Style)FindResource("StatLabel") });
        panel.Children.Add(new TextBlock { Text = value, Style = (Style)FindResource("StatValue"), TextTrimming = TextTrimming.CharacterEllipsis });
        StatsGrid.Children.Add(new Border { Style = (Style)FindResource("Card"), Margin = new Thickness(6), Child = panel });
    }

    void AddTile(string glyph, bool isIcon, string title, string description, Action action, bool enabled = true)
    {
        var content = new StackPanel();
        content.Children.Add(new TextBlock
        {
            Text = glyph, FontSize = isIcon ? 20 : 22, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 6),
            FontFamily = (FontFamily)FindResource(isIcon ? "Icons" : "Display"), Foreground = (Brush)FindResource("Accent"),
        });
        content.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 14 });
        content.Children.Add(new TextBlock { Text = description, Style = (Style)FindResource("Hint"), FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis });
        var tile = new Button { Style = (Style)FindResource("Tile"), Content = content, IsEnabled = enabled };
        tile.Click += (_, _) => action();
        QuickActions.Children.Add(tile);
    }

    // ================================================================ sauvegardes (barre du haut)

    void RefreshSaveList(string? selectPath = null)
    {
        selectPath ??= _save?.FilePath;
        List<SaveEntry> found;
        List<string> warnings;
        try { found = SaveLocator.FindAll(out warnings); }
        catch (Exception ex) { Toast("Impossible de lister les sauvegardes : " + ex.Message, ToastKind.Error); return; }

        var entries = new List<SaveListEntry>();
        foreach (var e in found)
        {
            if (e.IsProfile)
            {
                entries.Add(new SaveListEntry { Entry = e, Title = "Profil", Subtitle = "Banque · cartes" });
                continue;
            }
            try
            {
                var s = Bl4Save.Load(e.FilePath, e.SteamId);
                entries.Add(new SaveListEntry
                {
                    Entry = e, Title = s.CharacterName, Level = s.Level,
                    Subtitle = $"{Bl4Names.Character(s.ClassName)} · niv. {s.Level} · {e.FileName}",
                });
            }
            catch (Exception ex)
            {
                entries.Add(new SaveListEntry { Entry = e, Title = e.FileName, Subtitle = "Illisible : " + ex.Message });
            }
        }
        _entries = entries;
        BuildChips(selectPath);
        if (found.Count == 0)
        {
            EmptyStateText.Text = $"Aucune sauvegarde trouvée dans {SaveLocator.SaveGamesDir}";
            Toast(EmptyStateText.Text, ToastKind.Error);
        }
        else if (warnings.Count > 0) Toast(string.Join(" ", warnings), ToastKind.Info);
    }

    void BuildChips(string? selectPath)
    {
        _suppressSelection = true;
        SaveChips.Children.Clear();
        foreach (var e in _entries)
        {
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = e.Title, FontWeight = FontWeights.SemiBold, FontFamily = (FontFamily)FindResource("Display"), FontSize = 14 });
            text.Children.Add(new TextBlock { Text = e.Subtitle, Foreground = (Brush)FindResource("Muted"), FontSize = 11 });
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new TextBlock
            {
                Text = e.Entry.IsProfile ? "" : "", Style = (Style)FindResource("Icon"),
                Foreground = (Brush)FindResource("Accent"), Margin = new Thickness(0, 0, 10, 0),
            });
            content.Children.Add(text);
            var chip = new RadioButton
            {
                Style = (Style)FindResource("SaveChip"), GroupName = "Saves", Tag = e, Content = content,
                IsChecked = SamePath(e.Entry.FilePath, selectPath),
            };
            chip.Checked += Chip_Checked;
            SaveChips.Children.Add(chip);
        }
        _suppressSelection = false;
    }

    void SelectChip(string? path)
    {
        _suppressSelection = true;
        foreach (var chip in SaveChips.Children.OfType<RadioButton>())
            chip.IsChecked = chip.Tag is SaveListEntry e && SamePath(e.Entry.FilePath, path);
        _suppressSelection = false;
    }

    void Chip_Checked(object sender, RoutedEventArgs e)
    {
        if (_suppressSelection || sender is not RadioButton { Tag: SaveListEntry entry }) return;
        if (_save is not null && SamePath(_save.FilePath, entry.Entry.FilePath)) return;
        if (!ConfirmDiscard()) { SelectChip(_save?.FilePath); return; }
        LoadSave(entry.Entry);
    }

    void LoadSave(SaveEntry entry)
    {
        try { _save = Bl4Save.Load(entry.FilePath, entry.SteamId); }
        catch (Exception ex)
        {
            _save = null;
            Toast("Lecture impossible : " + ex.Message, ToastKind.Error);
            ShowPage(_page);
            UpdateSaveButton();
            return;
        }
        _yamlPending = false;
        SelectChip(entry.FilePath);
        UpdateNavAvailability();
        RefreshFields();
        RefreshItems();
        ConfigureArmory();
        ShowPage(_page);
        UpdateSaveButton();
    }

    bool ConfirmDiscard()
    {
        if (_save is null || (!_save.IsDirty && !_yamlPending)) return true;
        var r = MessageBox.Show(this,
            $"Les modifications de « {Path.GetFileName(_save.FilePath)} » ne sont pas enregistrées.\n\nLes enregistrer maintenant ?",
            "BL4 Trainer", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
        return r switch
        {
            MessageBoxResult.Yes => SaveCurrent(),
            MessageBoxResult.No => true,
            _ => false,
        };
    }

    void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!ConfirmDiscard()) { e.Cancel = true; return; }
        TrainerPanel.Shutdown();
    }

    void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmDiscard()) return;
        var path = _save?.FilePath;
        _save = null;
        RefreshSaveList(path);
        if (_entries.FirstOrDefault(x => SamePath(x.Entry.FilePath, path)) is { } entry) LoadSave(entry.Entry);
        else if (_entries.FirstOrDefault() is { } first) LoadSave(first.Entry);
        Toast("Sauvegardes rechargées depuis le disque.", ToastKind.Info);
    }

    void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        var dir = _save is not null ? Path.GetDirectoryName(_save.FilePath)! : SaveLocator.SaveGamesDir;
        OpenInExplorer(dir);
    }

    static void OpenInExplorer(string dir)
    {
        if (!Directory.Exists(dir)) return;
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
    }

    // ================================================================ inventaire

    void RefreshItems()
    {
        _items.Clear();
        if (_save is null) return;
        foreach (var it in Inventory.List(_save.Doc, _save.Kind))
        {
            var info = WeaponGenerator.Inspect(_catalog, it.Serial);
            _items.Add(new ItemRow
            {
                Slot = it.Slot, Serial = it.Serial, Equipped = it.Equipped, State = it.Equipped ? "Équipé" : "",
                Name = info.Name, LevelText = info.Level > 0 ? info.Level.ToString(Inv) : "",
                RarityBrush = WeaponEntry.BrushFor(info.Rarity),
            });
        }
        int weapons = _items.Count(r => !r.Name.StartsWith("Bouclier") && !r.Name.StartsWith("Grenade") && !r.Name.StartsWith("Kit")
                                         && !r.Name.StartsWith("Amélioration") && !r.Name.StartsWith("Mod de classe"));
        InvCount.Text = $"{_items.Count} objet(s), dont {weapons} arme(s)";
        if (_save.Kind == SaveKind.Character)
        {
            int lost = Inventory.LostLootSerials(_save.Doc).Count;
            LostLootText.Text = lost > 0 ? $"Objets perdus ({lost})" : "Objets perdus";
            LostLootButton.IsEnabled = lost > 0;
        }
    }

    void InvSearch_TextChanged(object sender, TextChangedEventArgs e) => _itemsView.Refresh();

    List<ItemRow> SelectedRows() => ItemsGrid.SelectedItems.Cast<ItemRow>().ToList();

    void GoArmory_Click(object sender, RoutedEventArgs e) => Go(NavArmory);

    void ConfigureArmory()
    {
        if (_save is null) { Armory.Configure(50, "sac à dos", false); return; }
        bool profile = _save.Kind == SaveKind.Profile;
        Armory.Configure(TargetLevel(), profile ? "banque" : "sac à dos", true);
        ArmorySubtitle.Text = profile
            ? "Toutes les armes du jeu, légendaires comprises. Elles vont dans la banque partagée."
            : $"Toutes les armes du jeu, légendaires comprises. Elles vont dans le sac de {_save.CharacterName}.";
    }

    /// <summary>Niveau visé : celui du personnage, ou le plus haut de tes personnages pour la banque.</summary>
    int TargetLevel() => _save?.Kind == SaveKind.Character
        ? _save.Level
        : Math.Max(1, _entries.Where(e => !e.Entry.IsProfile).Select(e => e.Level).DefaultIfEmpty(50).Max());

    void AddItems_Click(object sender, RoutedEventArgs e)
    {
        if (_save is null) return;
        var dlg = new SerialInputDialog { Owner = this };
        if (dlg.ShowDialog() != true) return;

        var ok = new List<string>();
        var errors = new List<string>();
        foreach (var line in dlg.Lines)
        {
            if (ItemSerial.TryNormalize(line, out var serial, out var err)) ok.Add(serial);
            else errors.Add($"« {(line.Length > 40 ? line[..40] + "…" : line)} » : {err}");
        }
        AddSerials(ok);
        if (errors.Count > 0)
            MessageBox.Show(this, $"{ok.Count} objet(s) ajouté(s).\n\nLignes ignorées :\n{string.Join("\n", errors.Take(12))}",
                "Ajouter des objets", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    void DuplicateItems_Click(object sender, RoutedEventArgs e) => AddSerials(SelectedRows().Select(r => r.Serial).ToList());

    void AddSerials(List<string> serials)
    {
        if (_save is null || serials.Count == 0) return;
        try { Inventory.Add(_save.Doc, _save.Kind, serials); }
        catch (Exception ex) { Toast("Ajout impossible : " + ex.Message, ToastKind.Error); return; }
        AfterChange();
        var first = WeaponGenerator.Inspect(_catalog, serials[0]).Name;
        Toast(serials.Count == 1
            ? $"Ajouté : {first} → {Inventory.ContainerLabel(_save.Kind).ToLowerInvariant()}. Pense à enregistrer."
            : $"{serials.Count} objets ajoutés ({first}…). Pense à enregistrer.");
    }

    void LevelItems_Click(object sender, RoutedEventArgs e) => LevelItems(useSelection: true);

    void LevelItems(bool useSelection)
    {
        if (_save is null) return;
        int level = TargetLevel();
        var rows = useSelection ? SelectedRows() : [];
        var (changed, skipped) = rows.Count > 0
            ? Inventory.SetLevel(_save.Doc, _save.Kind, rows.Select(r => r.Slot), level, onlyIfLower: false)
            : Inventory.SetLevel(_save.Doc, _save.Kind, _items.Select(r => r.Slot), level, onlyIfLower: true);
        AfterChange();
        Toast(changed == 0 && skipped == 0 ? $"Tout l'équipement est déjà au niveau {level} ou plus."
            : $"{changed} objet(s) passé(s) au niveau {level}" + (skipped > 0 ? $", {skipped} ignoré(s) (format inconnu)" : "") + ". Pense à enregistrer.");
    }

    void SendToBank_Click(object sender, RoutedEventArgs e)
    {
        if (_save is not { Kind: SaveKind.Character } save) return;
        if (GameProcess.IsRunning()) { WarnGameRunning(); return; }
        var rows = SelectedRows().Where(r => !r.Equipped).ToList();
        if (rows.Count == 0) { Toast("Sélectionne des objets non équipés à envoyer.", ToastKind.Info); return; }
        var profileEntry = _entries.FirstOrDefault(x => x.Entry.IsProfile && x.Entry.SteamId == save.SteamId);
        if (profileEntry is null) { Toast("profile.sav introuvable pour ce compte.", ToastKind.Error); return; }
        if (MessageBox.Show(this,
                $"Envoyer {rows.Count} objet(s) à la banque ?\n\nLa banque (profile.sav) est enregistrée tout de suite, avec une copie de sécurité. " +
                "Enregistre ensuite ce personnage pour retirer les objets de son sac.",
                "Envoyer à la banque", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            var profile = Bl4Save.Load(profileEntry.Entry.FilePath, save.SteamId);
            Inventory.Add(profile.Doc, SaveKind.Profile, rows.Select(r => r.Serial).ToList());
            profile.Write();
            Inventory.Remove(save.Doc, SaveKind.Character, rows.Select(r => r.Slot));
            AfterChange();
            Toast($"{rows.Count} objet(s) dans la banque. Enregistre ce personnage pour finir (Ctrl+S).");
        }
        catch (Exception ex) { Toast("Envoi impossible : " + ex.Message, ToastKind.Error); }
    }

    void RecoverLostLoot_Click(object sender, RoutedEventArgs e) => RecoverLostLoot();

    void RecoverLostLoot()
    {
        if (_save is not { Kind: SaveKind.Character }) return;
        int n = Inventory.RecoverLostLoot(_save.Doc);
        AfterChange();
        Toast(n == 0 ? "Aucun objet perdu à récupérer." : $"{n} objet(s) perdu(s) ramené(s) dans le sac. Pense à enregistrer.");
    }

    void RemoveItems_Click(object sender, RoutedEventArgs e)
    {
        if (_save is null) return;
        var rows = SelectedRows();
        var removable = rows.Where(r => !r.Equipped).ToList();
        if (removable.Count == 0)
        {
            if (rows.Count > 0) Toast("Les objets équipés ne peuvent pas être supprimés : déséquipe-les d'abord en jeu.", ToastKind.Info);
            return;
        }
        int skipped = rows.Count - removable.Count;
        if (MessageBox.Show(this,
                $"Supprimer {removable.Count} objet(s) ?" + (skipped > 0 ? $"\n({skipped} objet(s) équipé(s) ignoré(s))" : ""),
                "Supprimer", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        Inventory.Remove(_save.Doc, _save.Kind, removable.Select(r => r.Slot));
        AfterChange();
        Toast($"{removable.Count} objet(s) supprimé(s). Pense à enregistrer.");
    }

    void CopySerial_Click(object sender, RoutedEventArgs e)
    {
        var rows = SelectedRows();
        if (rows.Count == 0) { Toast("Sélectionne des objets à copier.", ToastKind.Info); return; }
        Clipboard.SetText(string.Join(Environment.NewLine, rows.Select(r => r.Serial)));
        Toast($"{rows.Count} code(s) copié(s) dans le presse-papiers.", ToastKind.Info);
    }

    // ================================================================ copies de sécurité

    void RefreshBackups()
    {
        var list = new List<BackupEntry>();
        if (Directory.Exists(BackupManager.Root))
        {
            foreach (var f in Directory.EnumerateFiles(BackupManager.Root, "*.sav", SearchOption.AllDirectories))
            {
                var dir = new DirectoryInfo(Path.GetDirectoryName(f)!);
                DateTime.TryParseExact(dir.Name, "yyyy-MM-dd_HH-mm-ss", Inv, DateTimeStyles.None, out var when);
                list.Add(new BackupEntry
                {
                    Path = f, When = when,
                    Title = when == default ? dir.Name : when.ToString("dddd d MMMM yyyy · HH:mm:ss", CultureInfo.CurrentCulture),
                    Subtitle = $"{Path.GetFileName(f)} · compte {dir.Parent?.Name}",
                    Size = $"{new FileInfo(f).Length / 1024.0:0.0} Ko",
                });
            }
        }
        BackupsList.ItemsSource = list.OrderByDescending(b => b.When).ToList();
    }

    void RefreshBackups_Click(object sender, RoutedEventArgs e) => RefreshBackups();

    void OpenBackupsFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(BackupManager.Root);
        OpenInExplorer(BackupManager.Root);
    }

    void RestoreBackup_Click(object sender, RoutedEventArgs e)
    {
        if (BackupsList.SelectedItem is not BackupEntry backup) { Toast("Sélectionne une copie à restaurer.", ToastKind.Info); return; }
        if (GameProcess.IsRunning()) { WarnGameRunning(); return; }
        if (!SaveLocator.TryFindSteamIdInPath(backup.Path, out var steamId)) { Toast("Compte de cette copie inconnu.", ToastKind.Error); return; }
        var name = Path.GetFileName(backup.Path);
        var dest = Path.Combine(SaveLocator.SaveGamesDir, steamId.ToString(Inv), "Profiles", "client", name);
        try { SaveCrypto.Decrypt(File.ReadAllBytes(backup.Path), steamId); }
        catch (Exception ex) { Toast("Copie illisible : " + ex.Message, ToastKind.Error); return; }
        if (_save is not null && SamePath(_save.FilePath, dest) && !ConfirmDiscard()) return;
        if (MessageBox.Show(this, $"Remplacer « {name} » par la copie du {backup.Title} ?\n\nLa version actuelle sera elle-même copiée avant.",
                "Restaurer", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            if (File.Exists(dest)) BackupManager.Backup(dest);
            File.Copy(backup.Path, dest, overwrite: true);
        }
        catch (Exception ex) { Toast("Échec de la restauration : " + ex.Message, ToastKind.Error); return; }
        _save = null;
        RefreshSaveList(dest);
        if (_entries.FirstOrDefault(x => SamePath(x.Entry.FilePath, dest)) is { } entry) LoadSave(entry.Entry);
        RefreshBackups();
        Toast($"{name} restauré depuis la copie du {backup.Title}.");
    }

    // ================================================================ YAML

    void LoadYamlText()
    {
        if (_save is null) return;
        _settingYaml = true;
        YamlBox.Text = _save.Doc.ToString();
        _settingYaml = false;
        _yamlPending = false;
        YamlStatus.Text = $"{_save.Doc.LineCount:N0} lignes. Modifie le texte puis clique « Valider et appliquer ».";
        UpdateSaveButton();
    }

    void YamlBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_settingYaml || _save is null || _yamlPending) return;
        _yamlPending = true;
        YamlStatus.Text = "Modifications non appliquées.";
        UpdateSaveButton();
    }

    bool ApplyYaml(string? text = null)
    {
        if (_save is null) return false;
        text = (text ?? YamlBox.Text).Replace("\r\n", "\n");
        if (!YamlDoc.TryValidate(text, out var err))
        {
            YamlStatus.Text = "YAML invalide : " + err;
            Toast("YAML invalide, rien n'a été appliqué : " + err, ToastKind.Error);
            return false;
        }
        _save.ReplaceYaml(text);
        LoadYamlText();
        AfterChange();
        YamlStatus.Text = "YAML appliqué. Pense à enregistrer.";
        Toast("YAML appliqué.");
        return true;
    }

    void YamlApply_Click(object sender, RoutedEventArgs e) => ApplyYaml();

    void YamlRevert_Click(object sender, RoutedEventArgs e) => LoadYamlText();

    void YamlExport_Click(object sender, RoutedEventArgs e)
    {
        if (_save is null) return;
        var dlg = new SaveFileDialog
        {
            Title = "Exporter le YAML", Filter = "YAML (*.yaml)|*.yaml",
            FileName = Path.GetFileNameWithoutExtension(_save.FilePath) + ".yaml",
        };
        if (dlg.ShowDialog(this) != true) return;
        var text = _yamlPending ? YamlBox.Text.Replace("\r\n", "\n") : _save.Doc.ToString();
        File.WriteAllText(dlg.FileName, text, Utf8);
        Toast("YAML exporté : " + dlg.FileName, ToastKind.Info);
    }

    void YamlImport_Click(object sender, RoutedEventArgs e)
    {
        if (_save is null) return;
        var dlg = new OpenFileDialog { Title = "Importer un YAML", Filter = "YAML (*.yaml;*.yml;*.txt)|*.yaml;*.yml;*.txt" };
        if (dlg.ShowDialog(this) == true) ApplyYaml(File.ReadAllText(dlg.FileName, Utf8));
    }

    void YamlSearch_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) FindNext();
    }

    void YamlFind_Click(object sender, RoutedEventArgs e) => FindNext();

    void FindNext()
    {
        var query = YamlSearch.Text;
        if (query.Length == 0) return;
        var text = YamlBox.Text;
        int start = YamlBox.SelectionStart + YamlBox.SelectionLength;
        int idx = text.IndexOf(query, Math.Min(start, text.Length), StringComparison.OrdinalIgnoreCase);
        if (idx < 0) idx = text.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) { YamlStatus.Text = $"« {query} » introuvable."; return; }
        YamlBox.Focus();
        YamlBox.Select(idx, query.Length);
        YamlBox.ScrollToLine(YamlBox.GetLineIndexFromCharacterIndex(idx));
    }

    // ================================================================ enregistrement

    void Save_Click(object sender, RoutedEventArgs e) => SaveCurrent();

    void SaveCommand_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (_save is not null && (_save.IsDirty || _yamlPending)) SaveCurrent();
    }

    bool SaveCurrent()
    {
        if (_save is null) return false;
        if (GameProcess.IsRunning()) { WarnGameRunning(); return false; }

        if (_yamlPending)
        {
            var r = MessageBox.Show(this, "Le texte YAML a été modifié sans être appliqué. L'appliquer avant d'enregistrer ?",
                "BL4 Trainer", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (r == MessageBoxResult.Cancel) return false;
            if (r == MessageBoxResult.Yes && !ApplyYaml()) return false;
            if (r == MessageBoxResult.No) LoadYamlText();
        }
        if (Keyboard.FocusedElement is TextBox tb && _fields.FirstOrDefault(f => f.Box == tb) is { } field) Commit(field);

        try
        {
            _save.Write();
            var path = _save.FilePath;
            RefreshSaveList(path);
            UpdateSaveButton();
            Toast($"Enregistré dans {Path.GetFileName(path)}. Une copie de sécurité a été faite.");
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Échec de l'enregistrement : " + ex.Message, "BL4 Trainer", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    void WarnGameRunning() =>
        MessageBox.Show(this,
            "Borderlands 4 est ouvert. Ferme complètement le jeu avant d'enregistrer : sinon il écrasera tes modifications à sa prochaine sauvegarde.",
            "Jeu ouvert", MessageBoxButton.OK, MessageBoxImage.Warning);

    void UpdateGameStatus()
    {
        _gameRunning = GameProcess.IsRunning();
        GameStatusText.Text = _gameRunning ? "Jeu lancé" : "Jeu fermé";
        GameStatusHint.Text = _gameRunning ? "Enregistrement bloqué · trainer dispo" : "Enregistrement possible";
        GameIcon.Foreground = (Brush)FindResource(_gameRunning ? "Accent" : "Faint");
        UpdateSaveButton();
    }

    void UpdateSaveButton()
    {
        bool dirty = _save is not null && (_save.IsDirty || _yamlPending);
        SaveButton.IsEnabled = dirty && !_gameRunning;
        SaveButtonText.Text = dirty ? "Enregistrer  •" : "Enregistrer";
        SaveButton.ToolTip = _gameRunning ? "Ferme Borderlands 4 pour pouvoir enregistrer." : "Enregistrer dans la sauvegarde (Ctrl+S)";
    }

    // ================================================================ notifications

    void Toast(string text, ToastKind kind = ToastKind.Success)
    {
        var bar = new Border
        {
            Width = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 12, 0),
            Background = (Brush)FindResource(kind switch { ToastKind.Success => "Ok", ToastKind.Error => "Danger", _ => "Accent" }),
        };
        DockPanel.SetDock(bar, Dock.Left);
        var dock = new DockPanel();
        dock.Children.Add(bar);
        dock.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        var shift = new TranslateTransform(0, 18);
        var toast = new Border
        {
            Background = (Brush)FindResource("Panel2"), BorderBrush = (Brush)FindResource("Line"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 12, 16, 12), Margin = new Thickness(0, 8, 0, 0),
            Effect = (System.Windows.Media.Effects.Effect)FindResource("SoftShadow"), Child = dock, Opacity = 0, RenderTransform = shift,
        };
        ToastHost.Children.Add(toast);
        while (ToastHost.Children.Count > 4) ToastHost.Children.RemoveAt(0);

        var appear = TimeSpan.FromMilliseconds(180);
        toast.BeginAnimation(OpacityProperty, new DoubleAnimation(1, appear));
        shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, appear) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(kind == ToastKind.Error ? 7 : 3.5) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(260));
            fade.Completed += (_, _) => ToastHost.Children.Remove(toast);
            toast.BeginAnimation(OpacityProperty, fade);
        };
        timer.Start();
    }

    static bool SamePath(string? a, string? b) =>
        a is not null && b is not null && string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
}
