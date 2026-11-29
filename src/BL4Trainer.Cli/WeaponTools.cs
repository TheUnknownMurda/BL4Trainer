using System.Text;
using System.Text.RegularExpressions;
using BL4Trainer.Core;

/// <summary>
/// bl4save weapons check <save.yaml>...   : décode les armes, vérifie l'aller-retour, les décrit
/// bl4save weapons generate [filtre]       : génère une arme par type/rareté et vérifie chaque code
/// </summary>
static class WeaponTools
{
    public static int Run(List<string> args, UTF8Encoding utf8)
    {
        var catalog = WeaponCatalog.Load();
        if (catalog is null) { Console.WriteLine("Catalogue introuvable."); return 2; }
        Console.WriteLine($"Catalogue : build {catalog.GameBuild}, {catalog.Types.Count} types, {catalog.Types.Sum(t => t.Comps.Count)} raretés");
        string mode = args.FirstOrDefault() ?? "generate";

        if (mode == "check")
        {
            int same = 0, diff = 0, other = 0;
            foreach (var file in args.Skip(1))
            {
                foreach (Match m in Regex.Matches(File.ReadAllText(file, utf8), @"serial: '(@U[^']+)'"))
                {
                    string s = m.Groups[1].Value;
                    var d = Bl4Serial.TryDecode(s);
                    if (d is null || !d.Complete) { other++; Console.WriteLine($"  INCOMPLET {s}"); continue; }
                    string again = Bl4Serial.Encode(d.Tokens);
                    if (again == s) same++; else { diff++; Console.WriteLine($"  DIFF {s}\n       {again}"); }
                    // Changement de niveau : le code doit rester décodable et porter le nouveau niveau.
                    var up = Bl4Serial.WithLevel(s, 50);
                    if (up is null || Bl4Serial.TryDecode(up) is not { Complete: true, Level: 50 } u || u.Tokens.Count != d.Tokens.Count)
                    { diff++; Console.WriteLine($"  NIVEAU KO {s}"); }
                    Console.WriteLine($"  {WeaponGenerator.Describe(catalog, s) ?? d.ToString()}");
                }
            }
            Console.WriteLine($"Aller-retour identique : {same}, différent : {diff}, autres objets ignorés : {other}");
            return diff == 0 ? 0 : 2;
        }

        string filter = args.Skip(1).FirstOrDefault() ?? "";
        int ok = 0, bad = 0;
        var rng = new Random(42);
        foreach (var type in catalog.Types)
        {
            foreach (var comp in type.Comps)
            {
                var w = WeaponGenerator.Generate(catalog, type, comp, 50, null, rng.Next(1, 4096));
                var d = Bl4Serial.TryDecode(w.Serial);
                bool valid = d is { Complete: true } && d.TypeIndex == type.Index && d.Level == 50
                             && Bl4Serial.Encode(d.Tokens) == w.Serial
                             && w.PartNames.Count >= (type.Name.EndsWith("_HW", StringComparison.Ordinal) ? 4 : 9);
                if (valid) ok++; else bad++;
                if (!valid || (filter.Length > 0 && (type.Name + "." + comp.ShortName).Contains(filter, StringComparison.OrdinalIgnoreCase)))
                {
                    Console.WriteLine($"{(valid ? "OK " : "KO ")} {type.Name} {comp.ShortName} ({w.PartNames.Count} pièces) {w.Serial}");
                    Console.WriteLine("     " + string.Join(' ', w.PartNames.Skip(1)));
                }
            }
        }
        Console.WriteLine($"Générées valides : {ok}, invalides : {bad}");
        return bad == 0 ? 0 : 2;
    }
}
