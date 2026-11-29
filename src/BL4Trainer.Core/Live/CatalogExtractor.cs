using System.Text.RegularExpressions;

namespace BL4Trainer.Core.Live;

/// <summary>Construit le catalogue des armes à partir des définitions chargées par le jeu.</summary>
public static partial class CatalogExtractor
{
    [GeneratedRegex(@"^[A-Za-z]{3}_[A-Za-z]{2}$")]
    private static partial Regex WeaponTypeName();

    public static WeaponCatalog Extract(LiveSession s, Action<string>? log = null)
    {
        var ue = s.UE;
        var ctx = s.Refresh();
        var r = ue.Resolve(ctx.Pawn, "ActiveWeapons.Slots[0].Weapon.Item.data.Identity")
                ?? throw new InvalidOperationException("Prends une arme en main pour extraire le catalogue.");
        var defs = InventoryDefs.Scan(ue, r.Container + (ulong)r.Prop.Offset, log);

        var catalog = new WeaponCatalog { ExtractedUtc = DateTime.UtcNow, GameBuild = SteamBuild(s.Mem.ModulePath) };
        foreach (var t in defs.Where(d => d.Kind == "type" && d.Name.Length > 0)) catalog.TypeNames.TryAdd(t.Index, t.Name);
        var children = defs.Where(d => d.Parent != 0).ToLookup(d => d.Parent);
        foreach (var t in defs.Where(d => d.Kind == "type").OrderBy(d => d.Index))
        {
            bool shared = t.Name == "Weapon";
            if (!shared && !WeaponTypeName().IsMatch(t.Name)) continue;
            var kids = children[t.Address].ToList();
            if (kids.Count == 0) continue;
            var ct = new CatalogType
            {
                Index = t.Index,
                Name = t.Name,
                Parts = kids.Where(k => k.Kind == "part").OrderBy(k => k.Index)
                            .Select(k => new CatalogPart { Index = k.Index, Name = k.Name, Slot = k.Slot, Description = k.Description }).ToList(),
                Comps = kids.Where(k => k.Kind == "comp").OrderBy(k => k.Index)
                            .Select(k => new CatalogComp { Index = k.Index, Name = k.Name }).ToList(),
            };
            if (shared) catalog.Shared = ct;
            else catalog.Types.Add(ct);
        }

        // Règles « nombre de pièces par type » des raretés de base (Weapon.base_comp_0X_…).
        var rulesProp = ue.FindProperty(ue.Type("InventoryCompDef"), "PartTypeSelectionRules");
        var countProp = ue.FindProperty(ue.Type("PartTypeSelectionRules"), "PartCount");
        if (rulesProp is not null && countProp is not null)
        {
            foreach (var comp in defs.Where(d => d.Kind == "comp" && d.Name.StartsWith("Weapon.base_comp_", StringComparison.Ordinal)))
            {
                var (_, _, valueOffset, pairs) = ue.MapEntries(comp.Address + (ulong)rulesProp.Offset, rulesProp);
                var rules = new Dictionary<string, SlotRule>();
                foreach (var pair in pairs)
                {
                    ulong count = pair + (ulong)valueOffset + (ulong)countProp.Offset;
                    rules[ue.ReadFName(pair)] = new SlotRule { Min = s.Mem.Read<int>(count), Max = s.Mem.Read<int>(count + 4) };
                }
                catalog.BaseRules[comp.Name[(comp.Name.IndexOf('.') + 1)..]] = rules;
            }
        }
        log?.Invoke($"Catalogue : {catalog.Types.Count} types d'armes, {catalog.Types.Sum(t => t.Comps.Count)} raretés/légendaires, " +
                    $"{catalog.Types.Sum(t => t.Parts.Count)} pièces");
        return catalog;
    }

    /// <summary>buildid Steam lu dans appmanifest_1285190.acf à partir du chemin de l'exe.</summary>
    public static string SteamBuild(string exePath)
    {
        try
        {
            for (var d = new DirectoryInfo(Path.GetDirectoryName(exePath)!); d is not null; d = d.Parent)
            {
                if (!d.Name.Equals("common", StringComparison.OrdinalIgnoreCase) || d.Parent is null) continue;
                var manifest = Path.Combine(d.Parent.FullName, "appmanifest_1285190.acf");
                if (!File.Exists(manifest)) return "";
                var m = Regex.Match(File.ReadAllText(manifest), "\"buildid\"\\s+\"(\\d+)\"");
                return m.Success ? m.Groups[1].Value : "";
            }
        }
        catch { }
        return "";
    }
}
