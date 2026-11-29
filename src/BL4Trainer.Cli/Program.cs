using System.Globalization;
using System.Text;
using BL4Trainer.Core;

Console.OutputEncoding = Encoding.UTF8;
var utf8 = new UTF8Encoding(false);

var positional = new List<string>();
ulong? idOverride = null;
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--id" && i + 1 < args.Length && ulong.TryParse(args[++i], NumberStyles.None, CultureInfo.InvariantCulture, out var id))
        idOverride = id;
    else positional.Add(args[i]);
}

if (positional.Count == 0) return Usage();

try
{
    switch (positional[0].ToLowerInvariant())
    {
        case "decrypt" when positional.Count >= 2:
        {
            var input = positional[1];
            var output = positional.Count >= 3 ? positional[2] : input + ".yaml";
            File.WriteAllBytes(output, SaveCrypto.Decrypt(File.ReadAllBytes(input), ResolveId(input)));
            Console.WriteLine($"Déchiffré -> {output}");
            return 0;
        }
        case "encrypt" when positional.Count >= 3:
        {
            var text = File.ReadAllText(positional[1], utf8).Replace("\r\n", "\n");
            if (!YamlDoc.TryValidate(text, out var err)) { Console.Error.WriteLine("YAML invalide : " + err); return 2; }
            File.WriteAllBytes(positional[2], SaveCrypto.Encrypt(utf8.GetBytes(text), ResolveId(positional[2])));
            Console.WriteLine($"Chiffré -> {positional[2]}");
            return 0;
        }
        case "selftest" when positional.Count >= 2:
            return SelfTest.Run(positional.Skip(1), idOverride, utf8);
        case "live":
            return BL4Trainer.Cli.LiveCommands.Run(positional.Skip(1).ToList());
        case "weapons":
            return WeaponTools.Run(positional.Skip(1).ToList(), utf8);
        default:
            return Usage();
    }
}
catch (Exception ex)
{
    Console.Error.WriteLine("Erreur : " + ex.Message);
    return 2;
}

ulong ResolveId(string path)
{
    if (idOverride is { } id) return id;
    if (SaveLocator.TryFindSteamIdInPath(path, out id)) return id;
    throw new ArgumentException("Steam ID introuvable dans le chemin : précise-le avec --id 7656…");
}

static int Usage()
{
    Console.WriteLine("""
        bl4save : outil en ligne de commande de BL4 Trainer

          bl4save decrypt <fichier.sav> [sortie.yaml] [--id <steamid64>]
          bl4save encrypt <fichier.yaml> <sortie.sav> [--id <steamid64>]
          bl4save selftest <fichier.sav | dossier>... [--id <steamid64>]
          bl4save live …                            exploration du jeu en cours (bl4save live pour l'aide)

        Le Steam ID est déduit du chemin (…\SaveGames\7656…\Profiles\client\) quand c'est possible.
        """);
    return 1;
}

static class SelfTest
{
    static int _failures;

    static void Check(bool ok, string what)
    {
        Console.WriteLine($"  [{(ok ? "OK" : "ÉCHEC")}] {what}");
        if (!ok) _failures++;
    }

    public static int Run(IEnumerable<string> targets, ulong? idOverride, UTF8Encoding utf8)
    {
        var files = targets.SelectMany(t => Directory.Exists(t) ? Directory.EnumerateFiles(t, "*.sav") : [t]).ToList();
        foreach (var file in files)
        {
            Console.WriteLine($"== {Path.GetFileName(file)}");
            ulong id = idOverride ?? (SaveLocator.TryFindSteamIdInPath(file, out var found) ? found
                : throw new ArgumentException("Steam ID introuvable : utilise --id"));

            var raw = File.ReadAllBytes(file);
            byte[] yaml;
            try
            {
                yaml = SaveCrypto.Decrypt(raw, id);
                Check(true, $"déchiffrement + contrôle adler32/longueur ({yaml.Length:N0} octets de YAML)");
            }
            catch (Exception ex) { Check(false, "déchiffrement : " + ex.Message); continue; }

            var text = utf8.GetString(yaml);
            Check(utf8.GetBytes(text).AsSpan().SequenceEqual(yaml), "UTF-8 sans perte");
            var enc = SaveCrypto.Encrypt(yaml, id);
            Check(SaveCrypto.Decrypt(enc, id).AsSpan().SequenceEqual(yaml), $"aller-retour chiffrement ({enc.Length:N0} octets, original {raw.Length:N0})");

            var doc = new YamlDoc(text);
            Check(doc.ToString() == text, "YamlDoc sans perte");
            Check(doc.UnparsedLines == 0, $"toutes les lignes comprises ({doc.UnparsedLines} non reconnues)");
            Check(YamlDoc.TryValidate(text, out var err), "YAML valide selon YamlDotNet " + err);

            if (Path.GetFileName(file).Equals("profile.sav", StringComparison.OrdinalIgnoreCase)) TestProfile(text, id, utf8);
            else TestCharacter(text, id, utf8);
        }
        Console.WriteLine(_failures == 0 ? "\nTout est OK." : $"\n{_failures} échec(s).");
        return _failures == 0 ? 0 : 2;
    }

    static void TestCharacter(string text, ulong id, UTF8Encoding utf8)
    {
        var doc = new YamlDoc(text);
        long? cash = doc.GetLong(Fields.Cash), eridium = doc.GetLong(Fields.Eridium),
              level = doc.GetLong(Fields.Level), xp = doc.GetLong(Fields.Xp), points = doc.GetLong(Fields.SkillPoints);
        Console.WriteLine($"  {doc.GetString("state/char_name")} ({doc.GetString("state/class")}) : niv. {level}, XP {xp}, argent {cash}, éridium {eridium}, points {points}");
        Check(cash is not null && eridium is not null && level is not null && xp is not null, "champs principaux trouvés");
        if (level is not null && xp is not null)
            Check(Leveling.LevelForXp(xp.Value) == level, $"courbe d'XP cohérente (XP {xp} -> niveau {Leveling.LevelForXp(xp.Value)})");
        if (level is not null && points is not null)
            Check(points == level - 1, "points de compétence = niveau - 1");

        var items = Inventory.List(doc, SaveKind.Character);
        var equippedSection = doc.Find("state/inventory/equipped_inventory/equipped")?.MapChildren
            .SelectMany(s => s.Items).Select(it => YamlDoc.Unquote(it.Child("serial")?.Value ?? "")).ToHashSet() ?? [];
        var flagged = items.Where(i => i.Equipped).Select(i => i.Serial).ToHashSet();
        Console.WriteLine($"  inventaire : {items.Count} objets, {flagged.Count} marqués équipés, {equippedSection.Count} dans la section « equipped »");
        Check(items.Count > 0, "inventaire lu");
        Check(flagged.SetEquals(equippedSection), "flags=1 du sac = objets de la section « equipped »");

        // Modifications typiques
        doc.Set(Fields.Cash, "123456789");
        doc.Set(Fields.Eridium, "4242");
        Fields.SetLevel(doc, 40);
        doc.Set($"{Fields.AmmoRoot}/pistol", "999");
        var victim = items.FirstOrDefault(i => !i.Equipped);
        if (victim is not null)
        {
            Inventory.Add(doc, SaveKind.Character, [victim.Serial, victim.Serial]);
            Inventory.Remove(doc, SaveKind.Character, [victim.Slot]);
        }

        var edited = doc.ToString();
        var re = new YamlDoc(edited);
        Check(re.GetLong(Fields.Cash) == 123456789 && re.GetLong(Fields.Eridium) == 4242, "argent et éridium modifiés");
        Check(re.GetLong(Fields.Level) == 40 && re.GetLong(Fields.Xp) == Leveling.SafeXpForLevel(40) && re.GetLong(Fields.SkillPoints) == 39
              && Leveling.LevelForXp(Leveling.SafeXpForLevel(40)) == 40,
            $"niveau 40, XP {Leveling.SafeXpForLevel(40):N0} (milieu du niveau), 39 points");
        Check(re.GetLong($"{Fields.AmmoRoot}/pistol") == 999, "munitions modifiées");
        if (victim is not null)
        {
            var after = Inventory.List(re, SaveKind.Character);
            Check(after.Count == items.Count + 1 && after.Count(i => i.Serial == victim.Serial) == items.Count(i => i.Serial == victim.Serial) + 1,
                "ajout de 2 copies + suppression de l'original");
            Check(after.Select(i => i.Slot).SequenceEqual(Enumerable.Range(0, after.Count).Select(n => $"slot_{n}")), "emplacements renumérotés sans trou");
            Check(after.Where(i => i.Equipped).Select(i => i.Serial).ToHashSet().SetEquals(flagged), "objets équipés intacts");
        }
        Check(re.UnparsedLines == 0, "YAML modifié entièrement compris");
        Check(YamlDoc.TryValidate(edited, out var err), "YAML modifié valide " + err);

        // Montée de niveau de tout l'équipement (copie équipée comprise) et objets perdus.
        var up = new YamlDoc(edited);
        var (changed, skipped) = Inventory.SetLevel(up, SaveKind.Character,
            Inventory.List(up, SaveKind.Character).Select(i => i.Slot), 60, onlyIfLower: true);
        var levels = Inventory.List(up, SaveKind.Character).Select(i => Bl4Serial.TryDecode(i.Serial)?.Level ?? -1).ToList();
        Check(skipped == 0 && changed > 0 && levels.All(l => l >= 60), $"objets montés au niveau 60 ({changed} modifiés, {skipped} ignorés)");
        var equippedSerials = up.Find(Inventory.Equipped)?.MapChildren.SelectMany(s => s.Items)
            .Select(it => YamlDoc.Unquote(it.Child("serial")?.Value ?? "")).ToHashSet() ?? [];
        Check(Inventory.List(up, SaveKind.Character).Where(i => i.Equipped).All(i => equippedSerials.Contains(i.Serial)),
            "section « équipé » mise à jour avec les nouveaux codes");
        int lost = Inventory.LostLootSerials(up).Count, before = Inventory.List(up, SaveKind.Character).Count;
        int recovered = Inventory.RecoverLostLoot(up);
        var afterLoot = new YamlDoc(up.ToString());
        Check(recovered == lost && Inventory.List(afterLoot, SaveKind.Character).Count == before + lost && Inventory.LostLootSerials(afterLoot).Count == 0,
            $"objets perdus récupérés ({lost})");
        Check(YamlDoc.TryValidate(afterLoot.ToString(), out var err2), "YAML après montée de niveau et objets perdus valide " + err2);
        Console.WriteLine($"  diff : {LineDiff(text, edited)}");
        var enc = SaveCrypto.Encrypt(utf8.GetBytes(edited), id);
        Check(utf8.GetString(SaveCrypto.Decrypt(enc, id)) == edited, "sauvegarde modifiée rechiffrée et relue");
    }

    static void TestProfile(string text, ulong id, UTF8Encoding utf8)
    {
        var doc = new YamlDoc(text);
        var tokens = Fields.VaultTokens.Select(t => doc.GetLong($"{Fields.VaultCurrencies}/{t.Key}")).ToList();
        Console.WriteLine($"  jetons de cartes : {string.Join(", ", tokens)} ; banque : {Inventory.List(doc, SaveKind.Profile).Count} objets");
        Check(tokens.All(t => t is not null), "jetons des cartes de coffre trouvés");

        doc.Set($"{Fields.VaultCurrencies}/vaultcard01_tokens", "999");
        const string sample = "@UgTestSerial0123456789";
        Inventory.Add(doc, SaveKind.Profile, [sample]);
        var edited = doc.ToString();
        var re = new YamlDoc(edited);
        Check(re.GetLong($"{Fields.VaultCurrencies}/vaultcard01_tokens") == 999, "jetons modifiés");
        Check(Inventory.List(re, SaveKind.Profile).Any(i => i.Serial == sample), "objet ajouté à la banque");
        Check(YamlDoc.TryValidate(edited, out var err), "YAML modifié valide " + err);
        Console.WriteLine($"  diff : {LineDiff(text, edited)}");
        var enc = SaveCrypto.Encrypt(utf8.GetBytes(edited), id);
        Check(utf8.GetString(SaveCrypto.Decrypt(enc, id)) == edited, "profil modifié rechiffré et relu");
    }

    static string LineDiff(string a, string b)
    {
        var left = a.Split('\n').GroupBy(l => l).ToDictionary(g => g.Key, g => g.Count());
        var right = b.Split('\n').GroupBy(l => l).ToDictionary(g => g.Key, g => g.Count());
        int removed = left.Sum(kv => Math.Max(0, kv.Value - right.GetValueOrDefault(kv.Key)));
        int added = right.Sum(kv => Math.Max(0, kv.Value - left.GetValueOrDefault(kv.Key)));
        return $"{removed} ligne(s) retirée(s)/modifiée(s), {added} ajoutée(s)/modifiée(s)";
    }
}
