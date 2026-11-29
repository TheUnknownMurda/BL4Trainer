using System.Text.RegularExpressions;

namespace BL4Trainer.Core;

public sealed record GeneratedWeapon(string Serial, IReadOnlyList<string> PartNames);

/// <summary>
/// Fabrique une arme complète comme le ferait le jeu, à partir du catalogue :
/// rareté (ou légendaire), puis une pièce par emplacement dans l'ordre du jeu,
/// les accessoires selon les règles de la rareté de base, les pièces uniques des légendaires,
/// et les accessoires compatibles avec le canon et la lunette choisis.
/// </summary>
public static partial class WeaponGenerator
{
    public static readonly string[] Elements = ["part_corrosive", "part_cryo", "part_fire", "part_radiation", "part_shock"];

    [GeneratedRegex(@"^part_barrel_(\d+)")] private static partial Regex BarrelFamily();
    [GeneratedRegex(@"^part_scope_(\d+)_lens_(\d+)")] private static partial Regex ScopeFamily();

    /// <param name="element">« part_fire »… ou null (Maliwan reçoit toujours un élément).</param>
    public static GeneratedWeapon Generate(WeaponCatalog catalog, CatalogType type, CatalogComp comp, int level, string? element, int seed)
    {
        var refs = new List<PartRef> { new(comp.Index) };
        var names = new List<string> { comp.ShortName };
        var used = new HashSet<int>();

        var bySlot = type.Parts.GroupBy(p => p.Slot)
            .ToDictionary(g => g.Key, g => g.OrderBy(p => p.ShortName, StringComparer.Ordinal).ToList(), StringComparer.Ordinal);
        string unique = comp.Unique;
        var otherUniques = type.Comps.Select(c => c.Unique).Where(u => u.Length > 0 && !u.Equals(unique, StringComparison.OrdinalIgnoreCase)).ToList();
        bool IsUnique(CatalogPart p) => unique.Length > 0 && p.ShortName.EndsWith("_" + unique, StringComparison.OrdinalIgnoreCase);
        bool IsOtherUnique(CatalogPart p) => otherUniques.Any(u => p.ShortName.EndsWith("_" + u, StringComparison.OrdinalIgnoreCase));

        var rules = catalog.BaseRules.FirstOrDefault(r => r.Key.StartsWith($"base_comp_{comp.RarityLevel:00}", StringComparison.Ordinal)).Value;
        int Count(string slot) => rules is not null && rules.TryGetValue(slot, out var r) ? Math.Max(r.Min, r.Max) : 1;

        void Add(CatalogPart p)
        {
            if (!used.Add(p.Index)) return;
            refs.Add(new PartRef(p.Index));
            names.Add(p.ShortName);
        }

        void AddShared(string shortName)
        {
            var p = catalog.Shared?.Parts.FirstOrDefault(x => x.ShortName == shortName);
            if (p is null || catalog.Shared is null) return;
            refs.Add(new PartRef(p.Index, catalog.Shared.Index));
            names.Add("Weapon." + p.ShortName);
        }

        /// Pièces candidates d'un emplacement : uniques de la légendaire d'abord, jamais celles d'une autre légendaire.
        List<CatalogPart> Candidates(string slot, Func<CatalogPart, bool>? prefer = null)
        {
            if (!bySlot.TryGetValue(slot, out var all)) return [];
            // Les pièces « licensed » (sous licence d'un autre fabricant) sont optionnelles, sauf chez Tediore où l'accessoire de lancer en est une.
            bool licensedOk = slot == "tediore_acc";
            var pool = all.Where(p => !IsOtherUnique(p) && (licensedOk || !p.ShortName.Contains("licensed", StringComparison.Ordinal))).ToList();
            var uniques = pool.Where(IsUnique).ToList();
            var rest = pool.Where(p => !IsUnique(p)).ToList();
            if (prefer is not null) rest = [.. rest.Where(prefer), .. rest.Where(p => !prefer(p))];
            return [.. uniques, .. rest];
        }

        CatalogPart? One(string slot, Func<CatalogPart, bool>? prefer = null)
        {
            var c = Candidates(slot, prefer).FirstOrDefault();
            if (c is not null) Add(c);
            return c;
        }

        void Many(string slot, int count, Func<CatalogPart, bool>? filter = null)
        {
            foreach (var p in Candidates(slot).Where(p => filter is null || filter(p) || IsUnique(p)).Take(count)) Add(p);
        }

        // Ordre des emplacements observé dans les codes du jeu.
        One("Body");
        Many("body_acc", Count("body_acc"));

        bool maliwan = type.Name.StartsWith("MAL", StringComparison.OrdinalIgnoreCase);
        string? ele = element ?? (maliwan ? "part_fire" : null);
        if (ele is not null)
        {
            // Élément partagé « Weapon.part_fire »… ({1:index}), sinon l'élément propre au type (armes lourdes).
            if (catalog.Shared?.Parts.Any(p => p.ShortName == ele) == true) AddShared(ele);
            else One("body_ele");
        }

        var barrel = One("barrel", p => Regex.IsMatch(p.ShortName, @"^part_barrel_\d+$"));
        string? barrelFamily = barrel is null ? null : BarrelFamily().Match(barrel.ShortName) is { Success: true } bm ? bm.Groups[1].Value : null;
        Many("barrel_acc", Count("barrel_acc"),
            p => barrelFamily is not null && Regex.IsMatch(p.ShortName, $@"^part_barrel_{barrelFamily}_[a-z]$"));

        One("tediore_acc", p => p.ShortName.EndsWith("_ted_shooting", StringComparison.Ordinal));
        One("magazine", p => Regex.IsMatch(p.ShortName, @"^part_mag_\d+$"));
        One("body_bolt");

        var scope = One("scope", p => !p.ShortName.Contains("ironsight", StringComparison.Ordinal));
        var sm = scope is null ? Match.Empty : ScopeFamily().Match(scope.ShortName);
        if (sm.Success)
            Many("scope_acc", Count("scope_acc"),
                p => Regex.IsMatch(p.ShortName, $@"^part_scope_acc_s{sm.Groups[1].Value}_l{sm.Groups[2].Value}_[a-z]$"));

        One("grip", p => Regex.IsMatch(p.ShortName, @"^part_grip_\d+[a-z]?$"));
        One("underbarrel");
        One("foregrip", p => Regex.IsMatch(p.ShortName, @"^part_foregrip_\d+$"));
        One("body_mag");

        return new GeneratedWeapon(Bl4Serial.EncodeWeapon(type.Index, level, seed, refs), names);
    }

    public sealed record ItemInfo(string Name, int Rarity, int Level, bool IsWeapon);

    /// <summary>Nom, rareté et niveau de n'importe quel objet (armes détaillées ; boucliers, grenades… par type).</summary>
    public static ItemInfo Inspect(WeaponCatalog? catalog, string serial)
    {
        var d = Bl4Serial.TryDecode(serial);
        if (d is null || d.TypeIndex < 0) return new ItemInfo("Code illisible", 0, 0, false);
        var type = catalog?.Types.FirstOrDefault(t => t.Index == d.TypeIndex);
        if (type is null)
        {
            string raw = catalog?.TypeNames.GetValueOrDefault(d.TypeIndex) ?? "";
            return new ItemInfo(GearName(raw, d.TypeIndex), 0, d.Level, false);
        }
        var comp = d.Parts.Count > 0 && d.Parts[0].Category is null ? type.Comps.FirstOrDefault(c => c.Index == d.Parts[0].Index) : null;
        string name = $"{type.Manufacturer} {type.WeaponClass}";
        if (comp is not null)
            name += " · " + Bl4Names.Rarity(comp.RarityLevel) + (comp.Unique.Length > 0 ? $" « {Bl4Names.Title(comp.Unique)} »" : "");
        var ele = d.Parts.Where(p => p.Category == catalog?.Shared?.Index)
            .Select(p => catalog!.Shared!.Parts.FirstOrDefault(x => x.Index == p.Index)?.ShortName)
            .FirstOrDefault(n => n is not null && Elements.Contains(n));
        if (ele is not null) name += " · " + Bl4Names.Element(ele);
        return new ItemInfo(name, comp?.RarityLevel ?? 0, d.Level, true);
    }

    /// <summary>« mal_shield » → « Bouclier Maliwan », « classmod_dark_siren » → « Mod de classe (Sirène) ».</summary>
    static string GearName(string raw, int index)
    {
        if (raw.Length == 0) return $"Objet (type {index})";
        string low = raw.ToLowerInvariant();
        if (low.StartsWith("classmod_", StringComparison.Ordinal))
            return "Mod de classe (" + Bl4Names.Character(low["classmod_".Length..]) + ")";
        string manufacturer = Bl4Names.Manufacturer(low);
        string kind = low.Contains("shield") ? "Bouclier"
                    : low.Contains("repair_kit") ? "Kit de réparation"
                    : low.Contains("grenade") ? "Grenade"
                    : low.Contains("enhancement") ? "Amélioration"
                    : low.Contains("gadget") ? "Gadget"
                    : raw;
        return manufacturer.Equals(low.Split('_')[0], StringComparison.OrdinalIgnoreCase) ? kind : $"{kind} {manufacturer}";
    }

    /// <summary>Description lisible d'un code d'arme (« Daedalus Mitraillette · Légendaire « Bloodstarved » · niv. 23 »).</summary>
    public static string? Describe(WeaponCatalog? catalog, string serial)
    {
        if (catalog is null || Bl4Serial.TryDecode(serial) is not { } d) return null;
        var type = catalog.Types.FirstOrDefault(t => t.Index == d.TypeIndex);
        if (type is null) return null;
        var comp = d.Parts.Count > 0 && d.Parts[0].Category is null ? type.Comps.FirstOrDefault(c => c.Index == d.Parts[0].Index) : null;
        string rarity = comp is null ? "" : " · " + Bl4Names.Rarity(comp.RarityLevel) + (comp.Unique.Length > 0 ? $" « {Bl4Names.Title(comp.Unique)} »" : "");
        var ele = d.Parts.Where(p => p.Category == catalog.Shared?.Index)
            .Select(p => catalog.Shared!.Parts.FirstOrDefault(x => x.Index == p.Index)?.ShortName)
            .FirstOrDefault(n => n is not null && Elements.Contains(n));
        string element = ele is null ? "" : " · " + Bl4Names.Element(ele);
        return $"{type.Manufacturer} {type.WeaponClass}{rarity}{element} · niv. {d.Level}";
    }
}
