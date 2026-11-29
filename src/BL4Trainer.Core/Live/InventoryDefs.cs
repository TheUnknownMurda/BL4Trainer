namespace BL4Trainer.Core.Live;

/// <summary>Une définition d'inventaire du jeu (type d'objet, pièce ou composition/rareté).</summary>
public sealed class InvDef
{
    public required ulong Address { get; init; }
    public required string Name { get; init; }          // ex. « DAD_SM », « DAD_SM.part_barrel_01 »
    public required int Index { get; init; }            // index dans le code d'objet
    public required int Scope { get; init; }            // 1 = racine (type), 2 = sous-index d'un parent
    public required ulong Parent { get; init; }
    public required string Kind { get; init; }          // "type", "part", "comp"
    public string Slot { get; init; } = "";             // type de pièce : body, barrel, magazine…
    public string Description { get; init; } = "";
}

/// <summary>
/// Lecture des définitions d'inventaire (base « Nexus » du jeu, non réfléchie).
/// Disposition observée sur la build 26007962 :
///   +0x08 → entrée d'index ; entrée +0x18 → TArray de morceaux de nom { int32 hash; FName nom } (12 octets)
///   +0x18 GbxSerialNumberIndex : +0x20 Category (FName), +0x28 scope, +0x29 status, +0x2A Index (int16)
///   +0x30 parent (pour scope 2), +0x40 type de pièce (FName), +0x88 description (FString)
/// </summary>
public static class InventoryDefs
{
    public static string DefName(UnrealRuntime ue, ulong def)
    {
        ulong entry = ue.Mem.Ptr(def + 0x08);
        if (!ProcessMemory.IsValidPtr(entry)) return "";
        // TArray à allocateur « inline » d'un élément : un nom en un seul morceau est stocké dans l'entrée (+0x08).
        ulong parts = ue.Mem.Ptr(entry + 0x18);
        int num = ue.Mem.Read<int>(entry + 0x20);
        if (parts == 0) { parts = entry + 0x08; num = Math.Max(num, 1); }
        if (!ProcessMemory.IsValidPtr(parts & ~3UL) || num is <= 0 or > 8) return "";
        var names = new string[num];
        for (int i = 0; i < num; i++) names[i] = ue.ReadFName(parts + (ulong)(i * 12) + 4);
        return string.Join('.', names);
    }

    static string FString(ProcessMemory mem, ulong at)
    {
        ulong data = mem.Ptr(at);
        int num = mem.Read<int>(at + 8);
        if (!ProcessMemory.IsValidPtr(data & ~1UL) || num is <= 1 or > 512) return "";
        var s = mem.ReadUtf16(data, num - 1);
        return s.All(c => c >= ' ' && c < 0xFFFF) ? s : "";
    }

    static bool LooksLikeDef(UnrealRuntime ue, ulong d, int invTypeName) =>
        ue.Mem.Read<int>(d + 0x20) == invTypeName && ue.Mem.Read<byte>(d + 0x28) is 1 or 2 && ue.Mem.Read<short>(d + 0x2A) >= 0;

    /// <summary>
    /// Toutes les définitions d'inventaire, retrouvées par balayage mémoire à partir des vtables
    /// d'une identité d'objet connue (l'arme en main).
    /// </summary>
    public static List<InvDef> Scan(UnrealRuntime ue, ulong identity, Action<string>? log = null)
    {
        var mem = ue.Mem;
        ulong typeDef = mem.Ptr(identity), compDef = mem.Ptr(identity + 8);
        ulong partsData = mem.Ptr(identity + 0x10);
        int partCount = mem.Read<int>(identity + 0x18);
        if (!ProcessMemory.IsValidPtr(typeDef) || !ProcessMemory.IsValidPtr(compDef) || partCount <= 0)
            throw new InvalidOperationException("Identité d'arme invalide (prends une arme en main).");
        int invType = mem.Read<int>(typeDef + 0x20);

        var vtables = new Dictionary<ulong, string>
        {
            [mem.Ptr(typeDef)] = "type",
            [mem.Ptr(compDef)] = "comp",
        };
        for (int i = 0; i < partCount; i++)
        {
            ulong p = mem.Ptr(partsData + (ulong)(i * 8));
            if (ProcessMemory.IsValidPtr(p)) vtables.TryAdd(mem.Ptr(p), "part");
        }

        // Zone des données Nexus : autour des définitions connues.
        ulong lo = Math.Min(typeDef, compDef) - (1UL << 31), hi = Math.Max(typeDef, compDef) + (1UL << 31);
        var found = new List<InvDef>();
        long scanned = 0;
        foreach (var r in mem.Regions(lo, hi))
        {
            if (r.Type == Native.MEM_IMAGE || (r.Protect & 0xFF) is 0x01 || (r.Protect & Native.PAGE_GUARD) != 0) continue;
            for (ulong off = 0; off < r.Size; off += 1 << 22)
            {
                int len = (int)Math.Min(1UL << 22, r.Size - off);
                var buf = mem.ReadBytes(r.Base + off, len);
                if (buf is null) continue;
                scanned += len;
                for (int i = 0; i + 8 <= len; i += 8)
                {
                    if (!vtables.TryGetValue(BitConverter.ToUInt64(buf, i), out var kind)) continue;
                    ulong d = r.Base + off + (ulong)i;
                    if (!LooksLikeDef(ue, d, invType)) continue;
                    found.Add(new InvDef
                    {
                        Address = d,
                        Name = DefName(ue, d),
                        Index = mem.Read<short>(d + 0x2A),
                        Scope = mem.Read<byte>(d + 0x28),
                        Parent = kind == "type" ? 0 : mem.Ptr(d + 0x30),
                        Kind = kind,
                        Slot = kind == "part" ? ue.ReadFName(d + 0x40) : "",
                        Description = kind == "part" ? FString(mem, d + 0x88) : "",
                    });
                }
            }
        }
        log?.Invoke($"{found.Count} définitions trouvées ({scanned >> 20} Mo balayés)");
        return found;
    }
}
