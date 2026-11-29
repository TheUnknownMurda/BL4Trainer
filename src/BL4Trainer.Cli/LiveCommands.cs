using System.Diagnostics;
using System.Globalization;
using BL4Trainer.Core;
using BL4Trainer.Core.Live;

namespace BL4Trainer.Cli;

/// <summary>Commandes d'exploration du jeu en cours d'exécution (lecture de la réflexion Unreal).</summary>
static class LiveCommands
{
    public const string Help = """
          bl4save live info                         état de la connexion et chaîne du joueur
          bl4save live find <texte>                 classes/structures dont le nom contient <texte>
          bl4save live props <Type> [~filtre]       propriétés (héritées) d'une classe ou structure
          bl4save live dump <racine[.chemin]> [profondeur] [~filtre]
          bl4save live comps <racine>               objets dont l'outer est <racine> (composants)
          bl4save live instances <Classe> [max]
          bl4save live get <racine.chemin>
          bl4save live set <racine.chemin> <valeur>
          bl4save live -                            lit plusieurs commandes sur l'entrée standard
          racines : engine gi lp pc pawn ps world gs, ou une adresse 0x…
        """;

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static int Run(IReadOnlyList<string> args)
    {
        if (args.Count == 0) { Console.WriteLine(Help); return 1; }
        var sw = Stopwatch.StartNew();
        using var s = LiveSession.Attach(msg => Console.WriteLine("  " + msg));
        Console.WriteLine($"  Connecté en {sw.Elapsed.TotalSeconds:0.0} s");

        if (args[0] == "-")
        {
            string? line;
            while ((line = Console.ReadLine()) is not null)
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0 || parts[0].StartsWith('#')) continue;
                Console.WriteLine($"\n> {line}");
                Execute(s, parts);
            }
            return 0;
        }
        return Execute(s, args.ToArray());
    }

    static int Execute(LiveSession s, string[] a)
    {
        var ue = s.UE;
        try
        {
            switch (a[0])
            {
                case "info": Info(s); return 0;
                case "find" when a.Length >= 2:
                    foreach (var n in ue.TypeNames.Where(n => n.Contains(a[1], StringComparison.OrdinalIgnoreCase)).Order().Take(300))
                        Console.WriteLine($"  {ue.ClassNameOf(ue.Type(n)),-28} {n}");
                    return 0;
                case "props" when a.Length >= 2:
                {
                    ulong t = ue.Type(a[1]);
                    if (t == 0) { Console.WriteLine("  type introuvable"); return 2; }
                    var filter = a.Skip(2).FirstOrDefault(x => x.StartsWith('~'))?[1..];
                    PrintType(s, 0, t, 0, "  ", filter, values: false);
                    return 0;
                }
                case "dump" when a.Length >= 2:
                {
                    int depth = a.Skip(2).Where(x => int.TryParse(x, out _)).Select(int.Parse).FirstOrDefault(1);
                    var filter = a.Skip(2).FirstOrDefault(x => x.StartsWith('~'))?[1..];
                    var (rootName, path) = Split(a[1]);
                    if (path.Length > 0 && ue.Resolve(Root(s, rootName), path) is { Prop.Type: "ArrayProperty" } arr)
                    {
                        Console.WriteLine($"== {arr.Prop.Name} : TArray<{ue.InnerTypeName(arr.Prop)}>");
                        PrintArray(s, arr.Container + (ulong)arr.Prop.Offset, arr.Prop, depth - 1, "  ");
                        return 0;
                    }
                    var (container, type, scalar) = Target(s, a[1]);
                    if (scalar is not null) { Console.WriteLine("  " + scalar); return 0; }
                    if (container == 0) { Console.WriteLine("  cible introuvable"); return 2; }
                    Console.WriteLine($"== {ue.Describe(container)} (type {ue.NameOf(type)})");
                    PrintType(s, container, type, depth, "  ", filter, values: true);
                    return 0;
                }
                case "comps" when a.Length >= 2:
                {
                    ulong root = Root(s, a[1]);
                    foreach (var o in ue.ObjectsWithOuter(root).Take(400)) Console.WriteLine("  " + ue.Describe(o));
                    return 0;
                }
                case "instances" when a.Length >= 2:
                {
                    int max = a.Length >= 3 && int.TryParse(a[2], out var m) ? m : 30;
                    foreach (var o in ue.InstancesOf(a[1]).Take(max)) Console.WriteLine($"  {ue.Describe(o)}  ({ue.PathOf(o)})");
                    return 0;
                }
                case "raw" when a.Length >= 2:
                {
                    // Mémoire brute : qwords avec interprétations (pointeur d'objet, 2 floats, 2 ints).
                    var (rootName, path) = Split(a[1]);
                    ulong addr = Root(s, rootName);
                    if (path.Length > 0)
                    {
                        if (ue.Resolve(addr, path) is not { } r) { Console.WriteLine("  introuvable"); return 2; }
                        addr = r.Container + (ulong)r.Prop.Offset;
                    }
                    int len = a.Length >= 3 ? Convert.ToInt32(a[2], 16) : 0x80;
                    for (int off = 0; off < len; off += 8)
                    {
                        ulong q = s.Mem.Ptr(addr + (ulong)off);
                        float f0 = BitConverter.Int32BitsToSingle((int)q), f1 = BitConverter.Int32BitsToSingle((int)(q >> 32));
                        string obj = ProcessMemory.IsValidPtr(q) && ProcessMemory.IsValidPtr(ue.ClassOf(q)) && ue.NameOf(ue.ClassOf(q)).Length > 0
                            ? "  -> " + ue.Describe(q) : "";
                        Console.WriteLine($"  +0x{off:X3}  {q:X16}  i({(int)q},{(int)(q >> 32)})  f({f0:0.###},{f1:0.###}){obj}");
                    }
                    return 0;
                }
                case "pools" when a.Length >= 2:
                {
                    // GameResourcePoolManager : TArray<FGameResourcePool> non réfléchi à +0x18.
                    var (rootName, path) = Split(a[1]);
                    var r = ue.Resolve(Root(s, rootName), path);
                    if (r is null) { Console.WriteLine("  introuvable"); return 2; }
                    ulong mgr = r.Value.Container + (ulong)r.Value.Prop.Offset;
                    int size = ue.StructSize(ue.Type("GameResourcePool"));
                    ulong data = s.Mem.Ptr(mgr + 0x18);
                    int num = s.Mem.Read<int>(mgr + 0x20);
                    Console.WriteLine($"  {num} jauges, taille 0x{size:X}, données 0x{data:X}");
                    for (int i = 0; i < Math.Min(num, 64); i++)
                    {
                        ulong e = s.Mem.Ptr(data + (ulong)(i * 16));   // TSharedPtr<FGameResourcePool> = { objet, compteur }
                        string def = ue.ReadFName(s.Mem.Ptr(e + 0x10) + 0x18);
                        Console.WriteLine($"  [{i,2}] id={s.Mem.Read<int>(e + 8),2} cur={s.Mem.Read<float>(e + 0xC8),10:0.##} max={s.Mem.Read<float>(e + 0x30),10:0.##} " +
                                          $"effMax={s.Mem.Read<float>(e + 0xD4),10:0.##} regenOff={s.Mem.Read<int>(e + 0xB4)}  {def}");
                    }
                    return 0;
                }
                case "fnames" when a.Length >= 2:
                {
                    // Cherche des FName plausibles (identifiants) dans une zone mémoire, en suivant les pointeurs sur 1 niveau.
                    ulong addr = Root(s, a[1]);
                    int len = a.Length >= 3 ? Convert.ToInt32(a[2], 16) : 0x100;
                    void Scan(ulong at, string prefix, int depth)
                    {
                        for (int off = 0; off < len; off += 4)
                        {
                            int idx = s.Mem.Read<int>(at + (ulong)off);
                            if (idx > 0 && (idx >> 16) < 600 && s.Mem.Read<int>(at + (ulong)off + 4) is >= 0 and < 64)
                            {
                                var n = ue.GetName(idx);
                                if (n.Length >= 4 && n.All(c => char.IsLetterOrDigit(c) || c is '_' or '.'))
                                    Console.WriteLine($"  {prefix}+0x{off:X3} : {n}");
                            }
                            if (depth > 0 && off % 8 == 0)
                            {
                                ulong p = s.Mem.Ptr(at + (ulong)off);
                                if (ProcessMemory.IsValidPtr(p)) Scan(p, $"{prefix}+0x{off:X}->", depth - 1);
                            }
                        }
                    }
                    Scan(addr, "", a.Length >= 4 ? int.Parse(a[3]) : 1);
                    return 0;
                }
                case "test" when a.Length >= 2:
                {
                    // Active des triches quelques secondes via le vrai Trainer, puis les désactive (jamais l'argent/l'éridium).
                    var ids = a[1].Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
                    int secs = a.Length >= 3 ? int.Parse(a[2], Inv) : 4;
                    Probe(s, "avant");
                    using var trainer = new Trainer();
                    var sw = Stopwatch.StartNew();
                    while (trainer.State != TrainerState.InGame && sw.Elapsed.TotalSeconds < 90) Thread.Sleep(250);
                    Console.WriteLine($"  trainer : {trainer.Status} ({sw.Elapsed.TotalSeconds:0.0} s)");
                    if (trainer.State != TrainerState.InGame) return 2;
                    foreach (var c in trainer.Cheats)
                        if ((ids.Contains(c.Id) || ids.Contains("all")) && c.Id is not ("cash" or "eridium")) c.Enabled = true;
                    Thread.Sleep(secs * 1000);
                    Probe(s, "pendant");
                    foreach (var c in trainer.Cheats.Where(c => c.Enabled)) Console.WriteLine($"  {c.Id,-10} {c.Problem ?? "OK"}");
                    foreach (var c in trainer.Cheats) c.Enabled = false;
                    Thread.Sleep(1200);
                    Probe(s, "après");
                    return 0;
                }
                case "identity" when a.Length >= 2:
                {
                    // InventoryIdentity (non réfléchie) : type, rareté, pièces, niveau.
                    var (rootName, path) = Split(a[1]);
                    ulong id = Root(s, rootName);
                    if (path.Length > 0)
                    {
                        if (ue.Resolve(id, path) is not { } r) { Console.WriteLine("  introuvable"); return 2; }
                        id = r.Container + (ulong)r.Prop.Offset;
                    }
                    string Def(ulong d)
                    {
                        if (!ProcessMemory.IsValidPtr(d & ~7UL)) return "null";
                        string row = ue.ReadFName(s.Mem.Ptr(d + 8) + 0xC);
                        string cat = ue.ReadFName(d + 0x20);
                        byte scope = s.Mem.Read<byte>(d + 0x28), status = s.Mem.Read<byte>(d + 0x29);
                        short index = s.Mem.Read<short>(d + 0x2A);
                        ulong parent = s.Mem.Ptr(d + 0x30);
                        return $"{row,-40} cat={cat,-10} scope={scope} status={status} index={index,4} vt=0x{s.Mem.Ptr(d):X} parent=0x{parent:X}";
                    }
                    Console.WriteLine($"  type  : {Def(s.Mem.Ptr(id))}");
                    Console.WriteLine($"  rareté: {Def(s.Mem.Ptr(id + 8))}");
                    Console.WriteLine($"  niveau: {s.Mem.Read<int>(id + 0xC4)}  (+0xC0={s.Mem.Read<int>(id + 0xC0)})");
                    ulong parts = s.Mem.Ptr(id + 0x10);
                    int n = s.Mem.Read<int>(id + 0x18);
                    for (int i = 0; i < Math.Min(n, 64); i++)
                        Console.WriteLine($"  pièce {i,2}: {Def(s.Mem.Ptr(parts + (ulong)(i * 8)))}");
                    return 0;
                }
                case "defs":
                {
                    // Catalogue des définitions d'inventaire : defs [filtre de nom]
                    var sw = Stopwatch.StartNew();
                    var r = ue.Resolve(s.Refresh().Pawn, "ActiveWeapons.Slots[0].Weapon.Item.data.Identity");
                    if (r is not { } x) { Console.WriteLine("  prends une arme en main"); return 2; }
                    var defs = InventoryDefs.Scan(ue, x.Container + (ulong)x.Prop.Offset, m => Console.WriteLine("  " + m));
                    Console.WriteLine($"  ({sw.Elapsed.TotalSeconds:0.0} s) types={defs.Count(d => d.Kind == "type")} comps={defs.Count(d => d.Kind == "comp")} pièces={defs.Count(d => d.Kind == "part")}");
                    var byAddr = defs.ToDictionary(d => d.Address);
                    string filter = a.Length >= 2 ? a[1] : "";
                    foreach (var d in defs.Where(d => d.Kind == "type").OrderBy(d => d.Index))
                    {
                        if (filter.Length > 0 && !d.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
                        var children = defs.Where(c => c.Parent == d.Address).OrderBy(c => c.Index).ToList();
                        Console.WriteLine($"  [{d.Index,3}] {d.Name,-24} {children.Count(c => c.Kind == "comp")} comps, {children.Count(c => c.Kind == "part")} pièces");
                        if (filter.Length == 0) continue;
                        foreach (var c in children)
                            Console.WriteLine($"        {c.Index,4} {c.Kind,-4} {c.Slot,-14} {c.Name,-55} {c.Description}");
                    }
                    return 0;
                }
                case "catalog":
                {
                    var cat = CatalogExtractor.Extract(s, m => Console.WriteLine("  " + m));
                    string outPath = a.Length >= 2 ? a[1] : WeaponCatalog.DefaultPath;
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
                    File.WriteAllText(outPath, cat.ToJson());
                    Console.WriteLine($"  écrit : {outPath} (build {cat.GameBuild})");
                    foreach (var (rarity, rules) in cat.BaseRules.OrderBy(k => k.Key))
                        Console.WriteLine($"  {rarity,-28} {string.Join("  ", rules.Select(x => $"{x.Key} {x.Value.Min}-{x.Value.Max}"))}");
                    foreach (var t in cat.Types)
                    {
                        var slots = t.Parts.GroupBy(p => p.Slot).Select(g => $"{g.Key}:{g.Count()}");
                        Console.WriteLine($"  [{t.Index,2}] {t.Name} {t.Manufacturer}/{t.WeaponClass} — {string.Join(' ', slots)}");
                    }
                    return 0;
                }
                case "dumpas" when a.Length >= 3:
                {
                    // Lit une adresse brute comme une structure réfléchie : dumpas 0xADDR NomDeStruct [profondeur]
                    ulong addr = Root(s, a[1]);
                    ulong t = ue.Type(a[2]);
                    if (t == 0) { Console.WriteLine("  type introuvable"); return 2; }
                    int depth = a.Length >= 4 ? int.Parse(a[3], Inv) : 1;
                    Console.WriteLine($"== {a[2]} @0x{addr:X} (taille 0x{ue.StructSize(t):X})");
                    PrintType(s, addr, t, depth, "  ", null, true);
                    return 0;
                }
                case "strings" when a.Length >= 2:
                {
                    // Cherche des FString (pointeur UTF-16 + longueur) et des chaînes ASCII pointées dans une zone.
                    ulong addr = Root(s, a[1]);
                    int len = a.Length >= 3 ? Convert.ToInt32(a[2], 16) : 0x100;
                    for (int off = 0; off + 12 <= len; off += 8)
                    {
                        ulong p = s.Mem.Ptr(addr + (ulong)off);
                        int num = s.Mem.Read<int>(addr + (ulong)off + 8);
                        if (!ProcessMemory.IsValidPtr(p & ~1UL)) continue;
                        if (num is > 1 and < 512)
                        {
                            var w = s.Mem.ReadUtf16(p, num - 1);
                            if (w.Length > 1 && w.All(c => c >= ' ' && c < 0x7F)) Console.WriteLine($"  +0x{off:X3} FString : \"{w}\"");
                        }
                        var ascii = s.Mem.ReadLatin1(p, 64);
                        int z = ascii.IndexOf('\0');
                        if (z > 3 && ascii[..z].All(c => c >= ' ' && c < 0x7F)) Console.WriteLine($"  +0x{off:X3} char*   : \"{ascii[..z]}\"");
                    }
                    return 0;
                }
                case "get" when a.Length >= 2:
                {
                    var (root, path) = Split(a[1]);
                    var r = ue.Resolve(Root(s, root), path);
                    Console.WriteLine(r is { } x ? $"  {x.Prop.Type} {x.Prop.Name} = {ue.FormatValue(x.Container, x.Prop)}" : "  introuvable");
                    return 0;
                }
                case "set" when a.Length >= 3:
                {
                    var (root, path) = Split(a[1]);
                    var r = ue.Resolve(Root(s, root), path);
                    if (r is not { } x) { Console.WriteLine("  introuvable"); return 2; }
                    bool ok = ue.WriteValue(x.Container, x.Prop, a[2]);
                    Console.WriteLine($"  {(ok ? "écrit" : "ÉCHEC")} : {x.Prop.Name} = {ue.FormatValue(x.Container, x.Prop)}");
                    return ok ? 0 : 2;
                }
                default:
                    Console.WriteLine(Help);
                    return 1;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("  erreur : " + ex.Message);
            return 2;
        }
    }

    static void Info(LiveSession s)
    {
        var ue = s.UE;
        var c = s.Refresh();
        Console.WriteLine($"  Objets      : {ue.ObjectCount:N0}");
        Console.WriteLine($"  Moteur      : {ue.Describe(c.Engine)}");
        Console.WriteLine($"  GameInstance: {ue.Describe(c.GameInstance)}");
        Console.WriteLine($"  LocalPlayer : {ue.Describe(c.LocalPlayer)}");
        Console.WriteLine($"  Controller  : {ue.Describe(c.Controller)}");
        Console.WriteLine($"  Pawn        : {ue.Describe(c.Pawn)}");
        if (c.Pawn != 0) Console.WriteLine($"                {string.Join(" < ", ue.Hierarchy(ue.ClassOf(c.Pawn)).Select(ue.NameOf))}");
        Console.WriteLine($"  PlayerState : {ue.Describe(c.PlayerState)}");
        Console.WriteLine($"  Monde       : {ue.Describe(c.World)}");
        Console.WriteLine($"  GameState   : {ue.Describe(c.GameState)} — joueurs : {c.PlayerCount}");
    }

    static void Probe(LiveSession s, string label)
    {
        var ue = s.UE;
        var f = new TrainerFrame(s, s.Refresh());
        string Get(ulong root, string path) => ue.Resolve(root, path) is { } r ? ue.FormatValue(r.Container, r.Prop) : "?";
        string Pool(string name)
        {
            var p = Bl4Game.Pools(f).FirstOrDefault(x => x.Name == name);
            return p.Address == 0 ? "?" : $"{Bl4Game.PoolCurrent(f, p):0.#}/{Bl4Game.PoolMax(f, p):0.#}";
        }
        string ammo = "?";
        foreach (var w in Bl4Game.ActiveWeapons(f))
            foreach (var b in Bl4Game.Behaviors(f, w))
                if (ammo == "?" && ue.IsA(ue.ClassOf(b), "WeaponBehavior_AmmoPool"))
                    ammo = $"{Get(b, "LoadedAmmo")}/{Get(b, "MaxLoadedAmmo.Value")} (réserve {Get(b, "SpareAmmo")})";
        ulong cash = Bl4Game.CurrencyAmount(f, "Cash"), eri = Bl4Game.CurrencyAmount(f, "eridium");
        ulong pawn = f.Ctx.Pawn;
        string fire = "?", sway = "?";
        foreach (var w in Bl4Game.ActiveWeapons(f))
            foreach (var b in Bl4Game.Behaviors(f, w))
            {
                ulong cls = ue.ClassOf(b);
                if (fire == "?" && ue.IsA(cls, "WeaponBehavior_Fire"))
                    fire = $"cadence {Get(b, "firerate.Value")} dispersion {Get(b, "spread.Value")}/{Get(b, "accuracyimpulse.Value")}";
                if (sway == "?" && ue.IsA(cls, "WeaponBehavior_Sway")) sway = Get(b, "scale.Value");
            }
        Console.WriteLine($"  [{label}] dégâts infligés x{Get(pawn, "DamageCauserData.DamageDealtMultiplier.Value")} | {fire} | balancement {sway} | " +
                          $"recharge kit {Get(pawn, "HealthState.RepairKitCooldown.Value")} s");
        Console.WriteLine($"  [{label}] dégâts reçus x{Get(pawn, "DamageState.DamageTakenMultiplier.Value")} | vie {Pool("Health")} | bouclier {Pool("Shield")} | " +
                          $"chargeur {ammo} | recharge compétence {Pool("Resource_DarkSiren_ActionSkill_PhaseFamiliar_Cooldown")} | énergie {Pool("Vault_Power")}");
        Console.WriteLine($"  [{label}] vitesse {Get(pawn, "CharacterMovement.MaxWalkSpeed")} | saut {Get(pawn, "CharacterMovement.JumpZVelocity")} | " +
                          $"gravité {Get(pawn, "CharacterMovement.GravityScale")} | mode {Get(pawn, "CharacterMovement.MovementMode")} | " +
                          $"temps {Get(f.Ctx.World, "PersistentLevel.WorldSettings.TimeDilation")} | argent {(cash == 0 ? "?" : s.Mem.Read<ulong>(cash))} | éridium {(eri == 0 ? "?" : s.Mem.Read<ulong>(eri))}");
    }

    static void PrintType(LiveSession s, ulong container, ulong type, int depth, string indent, string? filter, bool values)
    {
        var ue = s.UE;
        foreach (var t in ue.Hierarchy(type))
        {
            var props = ue.DeclaredProperties(t)
                .Where(p => filter is null || p.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) || (p.Type == "StructProperty" && depth > 0))
                .ToList();
            if (props.Count == 0) continue;
            Console.WriteLine($"{indent}-- {ue.NameOf(t)}");
            foreach (var p in props)
            {
                string typeName = p.Type == "StructProperty" ? ue.NameOf(p.Extra) : p.Type == "ArrayProperty" ? $"TArray<{ue.InnerTypeName(p)}>" : p.Type.Replace("Property", "");
                string head = $"{indent}[0x{p.Offset:X4}] {typeName,-26} {p.Name}";
                if (!values) { Console.WriteLine(head + (p.ArrayDim > 1 ? $"[{p.ArrayDim}]" : "")); continue; }
                bool match = filter is null || p.Name.Contains(filter, StringComparison.OrdinalIgnoreCase);
                if (match) Console.WriteLine($"{head} = {ue.FormatValue(container, p)}");
                if (depth <= 0) continue;
                if (p.Type == "StructProperty")
                {
                    if (match) PrintType(s, container + (ulong)p.Offset, p.Extra, depth - 1, indent + "    ", null, true);
                }
                else if (p.Type == "ArrayProperty" && match)
                    PrintArray(s, container + (ulong)p.Offset, p, depth - 1, indent + "    ");
                else if (p.Type == "MapProperty" && match)
                {
                    var (key, value, valueOffset, pairs) = ue.MapEntries(container + (ulong)p.Offset, p);
                    ulong m = container + (ulong)p.Offset;
                    var layout = Enumerable.Range(0, 8).Select(k => s.Mem.Read<int>(p.Address + (ulong)ue.Off.PropBase + 0x10 + (ulong)(k * 4)));
                    var tset = Enumerable.Range(0, 14).Select(k => s.Mem.Read<int>(m + (ulong)(k * 4)).ToString("X"));
                    Console.WriteLine($"{indent}    layout=[{string.Join(' ', layout)}] tset=[{string.Join(' ', tset)}] value.Elem={value.ElementSize}");
                    Console.WriteLine($"{indent}    TMap<{key.Type}, {(value.Type == "StructProperty" ? ue.NameOf(value.Extra) : value.Type)}> : {pairs.Count} entrée(s)");
                    foreach (var pair in pairs.Take(40))
                    {
                        string k = key.Type == "StructProperty" ? $"{{{ue.NameOf(key.Extra)}}}" : ue.FormatValue(pair - (ulong)key.Offset, key);
                        if (value.Type == "StructProperty")
                        {
                            Console.WriteLine($"{indent}    [{k}]");
                            if (key.Type == "StructProperty") PrintType(s, pair, key.Extra, depth - 1, indent + "        k ", null, true);
                            PrintType(s, pair + (ulong)valueOffset, value.Extra, depth - 1, indent + "        ", null, true);
                        }
                        else Console.WriteLine($"{indent}    [{k}] = {ue.FormatValue(pair + (ulong)valueOffset - (ulong)value.Offset, value)}");
                    }
                }
            }
        }
    }

    static void PrintArray(LiveSession s, ulong address, UProperty array, int depth, string indent)
    {
        var ue = s.UE;
        ulong data = s.Mem.Ptr(address);
        int num = s.Mem.Read<int>(address + 8);
        var inner = ue.ArrayInner(array);
        for (int i = 0; i < Math.Min(num, 12); i++)
        {
            ulong elem = data + (ulong)(i * inner.ElementSize);
            if (inner.Type == "StructProperty")
            {
                Console.WriteLine($"{indent}[{i}] {{{ue.NameOf(inner.Extra)}}} @0x{elem:X}");
                if (depth >= 0) PrintType(s, elem, inner.Extra, depth, indent + "    ", null, true);
            }
            else Console.WriteLine($"{indent}[{i}] {ue.FormatValue(elem - (ulong)inner.Offset, inner)}");
        }
        if (num > 12) Console.WriteLine($"{indent}… ({num} éléments)");
    }

    static (string Root, string Path) Split(string spec)
    {
        int dot = spec.IndexOf('.');
        return dot < 0 ? (spec, "") : (spec[..dot], spec[(dot + 1)..]);
    }

    static ulong Root(LiveSession s, string name)
    {
        if (name.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return ulong.Parse(name[2..], NumberStyles.HexNumber, Inv);
        var c = s.Refresh();
        return name.ToLowerInvariant() switch
        {
            "engine" => c.Engine,
            "gi" => c.GameInstance,
            "lp" => c.LocalPlayer,
            "pc" => c.Controller,
            "pawn" => c.Pawn,
            "ps" => c.PlayerState,
            "world" => c.World,
            "gs" => c.GameState,
            _ => throw new ArgumentException($"racine inconnue : {name}"),
        };
    }

    /// <summary>Objet ou structure désigné par « racine.chemin », ou valeur scalaire formatée.</summary>
    static (ulong Container, ulong Type, string? Scalar) Target(LiveSession s, string spec)
    {
        var ue = s.UE;
        var (rootName, path) = Split(spec);
        ulong root = Root(s, rootName);
        if (path.Length == 0) return (root, ue.ClassOf(root), null);
        if (ue.Resolve(root, path) is not { } r) return (0, 0, null);
        ulong a = r.Container + (ulong)r.Prop.Offset;
        if (r.Prop.IsObjectRef || r.Prop.Type == "WeakObjectProperty")
        {
            ulong o = ue.ReadObjectRef(a, r.Prop.Type);
            return (o, ue.ClassOf(o), null);
        }
        if (r.Prop.Type == "StructProperty") return (a, r.Prop.Extra, null);
        return (0, 0, $"{r.Prop.Type} {r.Prop.Name} = {ue.FormatValue(r.Container, r.Prop)}");
    }
}
