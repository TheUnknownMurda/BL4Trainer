using System.Text.Json;
using System.Text.Json.Serialization;

namespace BL4Trainer.Core;

/// <summary>Catalogue des armes extrait du jeu : types, raretés/légendaires, pièces et règles par rareté.</summary>
public sealed class WeaponCatalog
{
    public string GameBuild { get; set; } = "";
    public DateTime ExtractedUtc { get; set; }
    public List<CatalogType> Types { get; set; } = [];
    /// <summary>Catégorie partagée « Weapon » (index 1) : éléments, raretés de base, bonus de perle.</summary>
    public CatalogType? Shared { get; set; }
    /// <summary>Règles de nombre de pièces par rareté de base (ex. « base_comp_05_legendary » → body_acc 1..2).</summary>
    public Dictionary<string, Dictionary<string, SlotRule>> BaseRules { get; set; } = [];
    /// <summary>Nom de tous les types d'objets par index (boucliers, grenades, mods de classe…).</summary>
    public Dictionary<int, string> TypeNames { get; set; } = [];

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault };

    public string ToJson() => JsonSerializer.Serialize(this, Json);
    public static WeaponCatalog FromJson(string json) => JsonSerializer.Deserialize<WeaponCatalog>(json, Json) ?? new WeaponCatalog();

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BL4Trainer", "weapon_catalog.json");

    /// <summary>Catalogue enregistré (extrait du jeu), sinon celui fourni avec l'appli.</summary>
    public static WeaponCatalog? Load()
    {
        try
        {
            if (File.Exists(DefaultPath)) return FromJson(File.ReadAllText(DefaultPath));
            var bundled = Path.Combine(AppContext.BaseDirectory, "weapon_catalog.json");
            if (File.Exists(bundled)) return FromJson(File.ReadAllText(bundled));
            using var res = typeof(WeaponCatalog).Assembly.GetManifestResourceStream("BL4Trainer.Core.weapon_catalog.json");
            if (res is not null) return FromJson(new StreamReader(res).ReadToEnd());
        }
        catch { }
        return null;
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(DefaultPath)!);
        File.WriteAllText(DefaultPath, ToJson());
    }
}

public sealed class CatalogType
{
    public int Index { get; set; }
    public string Name { get; set; } = "";              // ex. DAD_SM
    public List<CatalogPart> Parts { get; set; } = [];
    public List<CatalogComp> Comps { get; set; } = [];

    [JsonIgnore] public string Manufacturer => Bl4Names.Manufacturer(Name);
    [JsonIgnore] public string WeaponClass => Bl4Names.WeaponClass(Name);
}

public sealed class CatalogPart
{
    public int Index { get; set; }
    public string Name { get; set; } = "";              // ex. DAD_SM.part_barrel_01_bloodstarved
    public string Slot { get; set; } = "";              // ex. barrel
    public string Description { get; set; } = "";

    [JsonIgnore] public string ShortName => Name[(Name.IndexOf('.') + 1)..];
}

public sealed class CatalogComp
{
    public int Index { get; set; }
    public string Name { get; set; } = "";              // ex. DAD_SM.comp_05_legendary_bloodstarved

    [JsonIgnore] public string ShortName => Name[(Name.IndexOf('.') + 1)..];
    /// <summary>01..06 (commun → perle).</summary>
    [JsonIgnore] public int RarityLevel => ShortName.Length > 6 && int.TryParse(ShortName.AsSpan(5, 2), out var r) ? r : 0;
    static readonly HashSet<string> RarityWords = new(StringComparer.OrdinalIgnoreCase)
        { "common", "uncommon", "rare", "epic", "legendary", "pearl", "pearlescent" };

    /// <summary>
    /// Nom propre d'une légendaire/perle/variante (« bloodstarved », « tradingup »), vide pour une rareté générique.
    /// comp_05_legendary_bloodstarved → bloodstarved ; comp_03_tradingup → tradingup ; comp_03_rare → "".
    /// </summary>
    [JsonIgnore] public string Unique
    {
        get
        {
            var parts = ShortName.Split('_').Skip(2).ToList();   // après « comp » et le numéro de rareté
            if (parts.Count > 0 && RarityWords.Contains(parts[0])) parts.RemoveAt(0);
            return string.Join('_', parts);
        }
    }
}

public sealed class SlotRule
{
    public int Min { get; set; }
    public int Max { get; set; }
}

public static class Bl4Names
{
    public static string Manufacturer(string typeName) => typeName.Split('_')[0].ToUpperInvariant() switch
    {
        "DAD" => "Daedalus",
        "JAK" => "Jakobs",
        "MAL" => "Maliwan",
        "ORD" => "Order",
        "BOR" => "Ripper",
        "TED" => "Tediore",
        "TOR" => "Torgue",
        "VLA" => "Vladof",
        var m => m,
    };

    public static string WeaponClass(string typeName) => typeName.Split('_').ElementAtOrDefault(1)?.ToUpperInvariant() switch
    {
        "PS" => "Pistolet",
        "SG" => "Fusil à pompe",
        "AR" => "Fusil d'assaut",
        "SM" => "Mitraillette",
        "SR" => "Fusil de précision",
        "HW" => "Arme lourde",
        var c => c ?? "",
    };

    public static string Rarity(int level) => level switch
    {
        1 => "Commune",
        2 => "Peu commune",
        3 => "Rare",
        4 => "Épique",
        5 => "Légendaire",
        6 => "Perle",
        _ => "?",
    };

    public static string Element(string partShortName) => partShortName switch
    {
        "part_corrosive" => "Corrosif",
        "part_cryo" => "Cryo",
        "part_fire" => "Incendiaire",
        "part_radiation" => "Radiation",
        "part_shock" => "Électrique",
        _ => partShortName.Replace("part_", ""),
    };

    /// <summary>Classe de personnage (« dark_siren », « DarkSiren ») → libellé.</summary>
    public static string Character(string raw) => raw.Replace("_", "").ToLowerInvariant() switch
    {
        "darksiren" => "Sirène",
        "exosoldier" => "Exo-soldat",
        "gravitar" => "Gravitar",
        "paladin" => "Paladin",
        _ => Title(raw),
    };

    public static string Difficulty(string raw) => raw.ToLowerInvariant() switch
    {
        "easy" => "Facile",
        "normal" => "Normal",
        "hard" => "Difficile",
        _ => raw,
    };

    /// <summary>« bloodstarved » → « Bloodstarved ».</summary>
    public static string Title(string raw) =>
        string.Join(' ', raw.Split('_', StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
}
