namespace BL4Trainer.Core.Live;

/// <summary>
/// Accès aux structures propres à Borderlands 4 (jauges, armes, monnaies).
/// Les offsets des champs réfléchis viennent de la réflexion ; seuls deux détails non réfléchis sont figés
/// (tableau des jauges du GameResourcePoolManager, nom de ligne de la définition d'une jauge), avec contrôles.
/// </summary>
public static class Bl4Game
{
    const ulong PoolArrayOffset = 0x18;     // GameResourcePoolManager : TArray<TSharedPtr<FGameResourcePool>>
    const ulong PoolDefOffset = 0x10;       // FGameResourcePool -> définition
    const ulong DefRowNameOffset = 0x18;    // définition -> FName de la ligne (« Health », « Shield »…)

    public readonly record struct Pool(ulong Address, string Name);

    sealed class Cache
    {
        public ulong Data;
        public int Num;
        public List<Pool> Pools = [];
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UnrealRuntime, Cache> PoolCache = new();

    /// <summary>Jauges du personnage (vie, bouclier, recharges de compétences, énergie…).</summary>
    public static IReadOnlyList<Pool> Pools(TrainerFrame f)
    {
        if (f.UE.Resolve(f.Ctx.Pawn, "ResourcePoolManager") is not { } r) return [];
        ulong mgr = r.Container + (ulong)r.Prop.Offset;
        ulong data = f.Mem.Ptr(mgr + PoolArrayOffset);
        int num = f.Mem.Read<int>(mgr + PoolArrayOffset + 8);
        if (!ProcessMemory.IsValidPtr(data) || num is <= 0 or > 256) return [];

        var cache = PoolCache.GetOrCreateValue(f.UE);
        if (cache.Data == data && cache.Num == num) return cache.Pools;
        var list = new List<Pool>(num);
        for (int i = 0; i < num; i++)
        {
            ulong pool = f.Mem.Ptr(data + (ulong)(i * 16));
            if (!ProcessMemory.IsValidPtr(pool)) continue;
            ulong def = f.Mem.Ptr(pool + PoolDefOffset);
            string name = ProcessMemory.IsValidPtr(def) ? f.UE.ReadFName(def + DefRowNameOffset) : "";
            list.Add(new Pool(pool, name));
        }
        cache.Data = data;
        cache.Num = num;
        cache.Pools = list;
        return list;
    }

    static int Offset(UnrealRuntime ue, string type, string prop) =>
        ue.FindProperty(ue.Type(type), prop)?.Offset ?? throw new InvalidOperationException($"{type}.{prop} introuvable");

    public static float PoolCurrent(TrainerFrame f, Pool p) => f.Mem.Read<float>(p.Address + (ulong)Offset(f.UE, "GameResourcePool", "CurrentValue"));

    public static float PoolMax(TrainerFrame f, Pool p)
    {
        float eff = f.Mem.Read<float>(p.Address + (ulong)Offset(f.UE, "GameResourcePool", "LastEffectiveMaxValue"));
        if (eff > 0) return eff;
        int max = Offset(f.UE, "GameResourcePool", "MaxValue") + Offset(f.UE, "GbxAttributeFloat", "Value");
        return f.Mem.Read<float>(p.Address + (ulong)max);
    }

    /// <summary>Remplit une jauge à son maximum. Retourne vrai si elle existe et a un maximum.</summary>
    public static bool Refill(TrainerFrame f, Pool p)
    {
        float max = PoolMax(f, p);
        if (max <= 0 || float.IsNaN(max)) return false;
        ulong cur = p.Address + (ulong)Offset(f.UE, "GameResourcePool", "CurrentValue");
        if (f.Mem.Read<float>(cur) < max) f.Mem.Write(cur, max);
        return true;
    }

    /// <summary>Armes en main (ActiveWeapons.Slots[].Weapon).</summary>
    public static IEnumerable<ulong> ActiveWeapons(TrainerFrame f)
    {
        if (f.UE.Resolve(f.Ctx.Pawn, "ActiveWeapons.Slots") is not { } r) yield break;
        ulong arr = r.Container + (ulong)r.Prop.Offset;
        ulong data = f.Mem.Ptr(arr);
        int num = f.Mem.Read<int>(arr + 8);
        var inner = f.UE.ArrayInner(r.Prop);
        int weaponOff = f.UE.FindProperty(inner.Extra, "Weapon")?.Offset ?? -1;
        if (!ProcessMemory.IsValidPtr(data) || weaponOff < 0 || num is <= 0 or > 16) yield break;
        for (int i = 0; i < num; i++)
        {
            ulong w = f.Mem.Ptr(data + (ulong)(i * inner.ElementSize + weaponOff));
            if (ProcessMemory.IsValidPtr(w)) yield return w;
        }
    }

    /// <summary>Comportements d'une arme (munitions, surchauffe…).</summary>
    public static IEnumerable<ulong> Behaviors(TrainerFrame f, ulong weapon)
    {
        var p = f.UE.FindProperty(f.UE.ClassOf(weapon), "behaviors");
        if (p is null) yield break;
        ulong data = f.Mem.Ptr(weapon + (ulong)p.Offset);
        int num = f.Mem.Read<int>(weapon + (ulong)p.Offset + 8);
        if (!ProcessMemory.IsValidPtr(data) || num is <= 0 or > 128) yield break;
        for (int i = 0; i < num; i++)
        {
            ulong b = f.Mem.Ptr(data + (ulong)(i * 8));
            if (ProcessMemory.IsValidPtr(b)) yield return b;
        }
    }

    /// <summary>Adresse du montant (UInt64) d'une monnaie du GbxCurrencyManager (« Cash », « eridium »…).</summary>
    public static ulong CurrencyAmount(TrainerFrame f, string name)
    {
        if (f.UE.Resolve(f.Ctx.Controller, "CurrencyManager.currencies") is not { } r) return 0;
        ulong arr = r.Container + (ulong)r.Prop.Offset;
        ulong data = f.Mem.Ptr(arr);
        int num = f.Mem.Read<int>(arr + 8);
        var inner = f.UE.ArrayInner(r.Prop);
        ulong currency = inner.Extra;
        int typeOff = f.UE.FindProperty(currency, "type")?.Offset ?? -1;
        var typeProp = f.UE.FindProperty(currency, "type");
        int nameOff = typeProp is null ? -1 : f.UE.FindProperty(typeProp.Extra, "Name")?.Offset ?? -1;
        int amountOff = f.UE.FindProperty(currency, "Amount")?.Offset ?? -1;
        if (!ProcessMemory.IsValidPtr(data) || typeOff < 0 || nameOff < 0 || amountOff < 0 || num is <= 0 or > 64) return 0;
        for (int i = 0; i < num; i++)
        {
            ulong e = data + (ulong)(i * inner.ElementSize);
            if (string.Equals(f.UE.ReadFName(e + (ulong)(typeOff + nameOff)), name, StringComparison.OrdinalIgnoreCase))
                return e + (ulong)amountOff;
        }
        return 0;
    }
}
