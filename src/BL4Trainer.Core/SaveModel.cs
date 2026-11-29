using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace BL4Trainer.Core;

public enum SaveKind { Character, Profile }

/// <summary>Une sauvegarde BL4 déchiffrée, modifiable en mémoire puis réécrite.</summary>
public sealed class Bl4Save
{
    static readonly UTF8Encoding Utf8 = new(false);

    public string FilePath { get; }
    public ulong SteamId { get; }
    public SaveKind Kind { get; }
    public YamlDoc Doc { get; private set; }
    string _savedText;

    Bl4Save(string path, ulong steamId, string text)
    {
        FilePath = path;
        SteamId = steamId;
        Kind = Path.GetFileName(path).Equals("profile.sav", StringComparison.OrdinalIgnoreCase) ? SaveKind.Profile : SaveKind.Character;
        Doc = new YamlDoc(text);
        _savedText = text;
    }

    public static Bl4Save Load(string path, ulong steamId) =>
        new(path, steamId, Utf8.GetString(SaveCrypto.Decrypt(File.ReadAllBytes(path), steamId)));

    public bool IsDirty => Doc.ToString() != _savedText;

    public void ReplaceYaml(string text) => Doc = new YamlDoc(text);

    public string CharacterName => Doc.GetString("state/char_name") ?? "?";
    public string ClassName => (Doc.GetString("state/class") ?? "").Replace("Char_", "");
    public int Level => (int)(Doc.GetLong(Fields.Level) ?? 1);

    /// <summary>
    /// Chiffre, vérifie l'aller-retour, sauvegarde l'original puis remplace le fichier.
    /// Retourne le chemin de la copie de sécurité.
    /// </summary>
    public string Write()
    {
        var text = Doc.ToString();
        if (!YamlDoc.TryValidate(text, out var err))
            throw new SaveFormatException("YAML invalide, rien n'a été écrit : " + err);

        var yaml = Utf8.GetBytes(text);
        var encrypted = SaveCrypto.Encrypt(yaml, SteamId);
        if (!SaveCrypto.Decrypt(encrypted, SteamId).AsSpan().SequenceEqual(yaml))
            throw new SaveFormatException("Vérification après chiffrement échouée, rien n'a été écrit.");

        var backup = BackupManager.Backup(FilePath);
        var tmp = FilePath + ".bl4trainer.tmp";
        File.WriteAllBytes(tmp, encrypted);
        File.Move(tmp, FilePath, overwrite: true);
        _savedText = text;
        return backup;
    }
}

/// <summary>Chemins YAML des valeurs éditables.</summary>
public static class Fields
{
    public const string Cash = "state/currencies/cash";
    public const string Eridium = "state/currencies/eridium";
    public const string Level = "state/experience/[type=Character]/level";
    public const string Xp = "state/experience/[type=Character]/points";
    public const string SkillPoints = "progression/point_pools/characterprogresspoints";
    public const string AmmoRoot = "state/ammo";
    public const string VaultCurrencies = "domains/local/shared/currencies";

    public static readonly (string Key, string Label)[] Ammo =
    [
        ("pistol", "Pistolet"),
        ("smg", "Mitraillette (SMG)"),
        ("assaultrifle", "Fusil d'assaut"),
        ("shotgun", "Fusil à pompe"),
        ("sniper", "Fusil de précision"),
        ("repairkit", "Kit de réparation"),
    ];

    public static readonly (string Key, string Label)[] VaultTokens =
    [
        ("vaultcard01_tokens", "Carte de coffre 1"),
        ("vaultcard02_tokens", "Carte de coffre 2"),
        ("vaultcard03_tokens", "Carte de coffre 3"),
        ("vaultcard04_tokens", "Carte de coffre 4"),
        ("vaultcard05_tokens", "Carte de coffre 5"),
    ];

    /// <summary>
    /// Change le niveau comme le jeu le ferait : XP ramenée au minimum du niveau si elle n'y correspond plus,
    /// points de compétence = niveau − 1.
    /// </summary>
    public static void SetLevel(YamlDoc doc, int level)
    {
        level = Math.Clamp(level, 1, Leveling.MaxLevel);
        if (doc.GetLong(Level) == level) return;
        doc.Set(Level, Str(level));
        // Milieu de la plage du niveau : la courbe du jeu diffère légèrement de la formule (≈ 0,1 %).
        doc.Set(Xp, Str(Leveling.SafeXpForLevel(level)));
        doc.Set(SkillPoints, Str(level - 1));
    }

    // Statistiques affichées sur l'accueil.
    public const string Playtime = "state/total_playtime";
    public const string Difficulty = "state/player_difficulty";
    public const string Kills = "stats/challenge/kills_all";

    static string Str(long v) => v.ToString(CultureInfo.InvariantCulture);
}

public static class Leveling
{
    /// <summary>60 depuis le Story Pack 1 (mars 2026), 70 depuis la version 1.10 (septembre 2026).</summary>
    public const int MaxLevel = 70;

    /// <summary>
    /// Courbe d'XP approchée : 60 × niveau^2,8 − 60. Le jeu utilise une table très proche
    /// (niveau 23 : 390 372 contre 390 120 ici), d'où <see cref="SafeXpForLevel"/> pour écrire une valeur sûre.
    /// </summary>
    public static long MinXpForLevel(int level) =>
        level <= 1 ? 0 : (long)Math.Ceiling(60.0 * Math.Pow(level, 2.8) - 60.0);

    /// <summary>XP au milieu de la plage du niveau : le jeu affichera ce niveau quelle que soit la petite différence de courbe.</summary>
    public static long SafeXpForLevel(int level) =>
        level <= 1 ? MinXpForLevel(2) / 2 : (MinXpForLevel(level) + MinXpForLevel(level + 1)) / 2;

    public static int LevelForXp(long xp)
    {
        int level = 1;
        while (level < MaxLevel && xp >= MinXpForLevel(level + 1)) level++;
        return level;
    }
}

public sealed record InventoryItem(string Slot, string Serial, bool Equipped);

/// <summary>Sac à dos (sauvegarde de personnage) ou banque (profile.sav).</summary>
public static class Inventory
{
    public const string Backpack = "state/inventory/items/backpack";
    public const string Bank = "domains/local/shared/inventory/items/bank";

    public static string ContainerPath(SaveKind kind) => kind == SaveKind.Profile ? Bank : Backpack;
    public static string ContainerLabel(SaveKind kind) => kind == SaveKind.Profile ? "Banque" : "Sac à dos";

    public static List<InventoryItem> List(YamlDoc doc, SaveKind kind)
    {
        var list = new List<InventoryItem>();
        if (doc.Find(ContainerPath(kind)) is not { } container) return list;
        foreach (var slot in container.MapChildren)
        {
            if (slot.Child("serial") is not { } serial) continue;
            // Les objets équipés sont aussi dans le sac, avec le bit 1 de « flags ».
            bool equipped = long.TryParse(YamlDoc.Unquote(slot.Child("flags")?.Value ?? "0"), out var flags) && (flags & 1) != 0;
            list.Add(new InventoryItem(slot.Key!, YamlDoc.Unquote(serial.Value), equipped));
        }
        return list;
    }

    public static void Add(YamlDoc doc, SaveKind kind, IReadOnlyCollection<string> serials)
    {
        if (serials.Count == 0) return;
        var container = doc.EnsureMap(ContainerPath(kind));
        int next = container.MapChildren
            .Select(c => c.Key!.StartsWith("slot_") && int.TryParse(c.Key[5..], out var n) ? n : -1)
            .DefaultIfEmpty(-1).Max() + 1;
        var lines = new List<string>();
        foreach (var s in serials)
        {
            lines.Add($"slot_{next++}: ");
            lines.Add("  serial: " + YamlDoc.Quote(s));
        }
        doc.AppendChildren(container, lines);
    }

    public const string Equipped = "state/inventory/equipped_inventory/equipped";
    public const string LostLoot = "state/lostloot/items";

    /// <summary>
    /// Change le niveau d'objets (tous types, tant que le code est entièrement compris).
    /// Met aussi à jour la copie de l'objet dans la section « équipé ». Retourne (modifiés, ignorés).
    /// </summary>
    public static (int Changed, int Skipped) SetLevel(YamlDoc doc, SaveKind kind, IEnumerable<string> slotKeys, int level, bool onlyIfLower)
    {
        var path = ContainerPath(kind);
        var renamed = new Dictionary<string, string>(StringComparer.Ordinal);
        int changed = 0, skipped = 0;
        foreach (var key in slotKeys.Distinct())
        {
            if (doc.Find($"{path}/{key}/serial") is not { } node) continue;
            string serial = YamlDoc.Unquote(node.Value);
            var decoded = Bl4Serial.TryDecode(serial);
            if (decoded is null) { skipped++; continue; }
            if (onlyIfLower && decoded.Level >= level) continue;
            var updated = Bl4Serial.WithLevel(serial, level);
            if (updated is null) { skipped++; continue; }
            doc.SetValue(node, YamlDoc.Quote(updated));
            renamed[serial] = updated;
            changed++;
        }
        if (kind == SaveKind.Character && doc.Find(Equipped) is { } equipped)
        {
            foreach (var slot in equipped.MapChildren)
                foreach (var item in slot.Items)
                    if (item.Child("serial") is { } s && renamed.TryGetValue(YamlDoc.Unquote(s.Value), out var nu))
                        doc.SetValue(s, YamlDoc.Quote(nu));
        }
        return (changed, skipped);
    }

    /// <summary>Codes des objets en attente dans la machine des objets perdus.</summary>
    public static List<string> LostLootSerials(YamlDoc doc) =>
        doc.Find(LostLoot)?.Items.Select(i => i.Child("serial")).Where(s => s is not null)
            .Select(s => YamlDoc.Unquote(s!.Value)).ToList() ?? [];

    /// <summary>Déplace tous les objets perdus dans le sac à dos. Retourne leur nombre.</summary>
    public static int RecoverLostLoot(YamlDoc doc)
    {
        var serials = LostLootSerials(doc);
        if (serials.Count == 0) return 0;
        Add(doc, SaveKind.Character, serials);
        while (doc.Find(LostLoot)?.Items.LastOrDefault() is { } item) doc.Remove(item);
        return serials.Count;
    }

    /// <summary>Supprime des emplacements puis renumérote slot_0..slot_N sans trou, comme le jeu les écrit.</summary>
    public static void Remove(YamlDoc doc, SaveKind kind, IEnumerable<string> slotKeys)
    {
        var path = ContainerPath(kind);
        foreach (var key in slotKeys.Distinct())
            if (doc.Find(path + "/" + key) is { } node) doc.Remove(node);

        if (doc.Find(path) is not { } container) return;
        int i = 0;
        foreach (var slot in container.MapChildren.Where(c => c.Key!.StartsWith("slot_")).ToList())
        {
            var want = $"slot_{i++}";
            if (slot.Key != want) doc.RenameKey(slot, want);
        }
    }
}

public static class ItemSerial
{
    /// <summary>Accepte un code collé tel quel (avec ou sans guillemets, « serial: », « - »).</summary>
    public static bool TryNormalize(string input, out string serial, out string? error)
    {
        var s = input.Trim();
        if (s.StartsWith("- ", StringComparison.Ordinal)) s = s[2..].Trim();
        if (s.StartsWith("serial:", StringComparison.OrdinalIgnoreCase)) s = s[7..].Trim();
        if (s.Length >= 2 && ((s[0] == '\'' && s[^1] == '\'') || (s[0] == '"' && s[^1] == '"'))) s = s[1..^1];
        serial = s;

        if (!s.StartsWith("@U", StringComparison.Ordinal)) { error = "un code d'objet BL4 commence par « @U »"; return false; }
        if (s.Length < 12) { error = "code trop court"; return false; }
        foreach (var c in s)
        {
            if (c <= ' ' || c > '~' || c is '\'' or '"' or '\\') { error = $"caractère non autorisé « {c} »"; return false; }
        }
        error = null;
        return true;
    }
}

public sealed record SaveEntry(string FilePath, ulong SteamId)
{
    public string FileName => Path.GetFileName(FilePath);
    public bool IsProfile => FileName.Equals("profile.sav", StringComparison.OrdinalIgnoreCase);
}

public static class SaveLocator
{
    public static string GameDocumentsDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Borderlands 4");

    public static string SaveGamesDir => Path.Combine(GameDocumentsDir, "Saved", "SaveGames");

    public static List<SaveEntry> FindAll(out List<string> warnings)
    {
        warnings = [];
        var list = new List<SaveEntry>();
        if (!Directory.Exists(SaveGamesDir)) return list;

        foreach (var dir in Directory.EnumerateDirectories(SaveGamesDir))
        {
            var name = Path.GetFileName(dir);
            if (!TryParseSteamId(name, out var id))
            {
                warnings.Add($"Dossier « {name} » ignoré : seuls les comptes Steam sont pris en charge.");
                continue;
            }
            var client = Path.Combine(dir, "Profiles", "client");
            if (Directory.Exists(client))
                list.AddRange(Directory.EnumerateFiles(client, "*.sav").Select(f => new SaveEntry(f, id)));
        }

        return [.. list
            .OrderBy(e => e.IsProfile)
            .ThenBy(e => int.TryParse(Path.GetFileNameWithoutExtension(e.FileName), out var n) ? n : int.MaxValue)
            .ThenBy(e => e.FileName, StringComparer.OrdinalIgnoreCase)];
    }

    public static bool TryParseSteamId(string s, out ulong id) =>
        ulong.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out id) && s.Length == 17 && s.StartsWith("7656", StringComparison.Ordinal);

    /// <summary>Cherche le dossier Steam ID (…\SaveGames\7656…\Profiles\client\x.sav) dans le chemin.</summary>
    public static bool TryFindSteamIdInPath(string path, out ulong id)
    {
        id = 0;
        for (var d = new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(path))!); d is not null; d = d.Parent)
            if (TryParseSteamId(d.Name, out id)) return true;
        return false;
    }
}

public static class BackupManager
{
    public static string Root => Path.Combine(SaveLocator.GameDocumentsDir, "BL4Trainer_Backups");

    /// <summary>Copie le fichier dans BL4Trainer_Backups\&lt;SteamID&gt;\&lt;date&gt;\ et retourne le chemin de la copie.</summary>
    public static string Backup(string savePath)
    {
        var account = SaveLocator.TryFindSteamIdInPath(savePath, out var id) ? id.ToString(CultureInfo.InvariantCulture) : "autre";
        var dir = Path.Combine(Root, account, DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(dir);
        var dest = Path.Combine(dir, Path.GetFileName(savePath));
        File.Copy(savePath, dest, overwrite: true);
        return dest;
    }
}

public static class GameProcess
{
    public static bool IsRunning()
    {
        var procs = Process.GetProcessesByName("Borderlands4");
        foreach (var p in procs) p.Dispose();
        return procs.Length > 0;
    }
}
