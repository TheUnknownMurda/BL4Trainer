using System.Runtime.CompilerServices;

namespace BL4Trainer.Core.Live;

/// <summary>Liste des triches. Les chemins sont des noms de propriétés Unreal, résolus à l'exécution.</summary>
public static class Bl4Cheats
{
    const int VkNumpad0 = 0x60;
    const ulong MoneyTarget = 999_999_999;

    const int VkMultiply = 0x6A, VkSubtract = 0x6D, VkDivide = 0x6F;

    public static List<Cheat> Build()
    {
        var damageTaken = new AttributeOverride("DamageState.DamageTakenMultiplier", 0f);
        var repkit = new AttributeOverride("HealthState.RepairKitCooldown", 0.5f);
        var damageDealt = new AttributeTracker();
        var fireRate = new AttributeTracker();
        var accuracy = new AttributeTracker();
        return
        [
            new Cheat
            {
                Id = "god", Label = "Mode dieu", Category = "Survie",
                Description = "Aucun dégât reçu, vie et bouclier toujours pleins.",
                HotkeyVk = VkNumpad0 + 1, HotkeyLabel = "Num 1",
                Apply = (f, _) =>
                {
                    bool ok = damageTaken.Apply(f, f.Ctx.Pawn);
                    foreach (var p in Bl4Game.Pools(f))
                        if (p.Name is "Health" or "Shield") ok |= Bl4Game.Refill(f, p);
                    return ok;
                },
                Restore = (f, _) => damageTaken.Restore(f, f.Ctx.Pawn),
            },
            new Cheat
            {
                Id = "repkit", Label = "Kit de réparation sans recharge", Category = "Survie",
                Description = "Le kit de réparation se recharge presque instantanément.",
                HotkeyVk = VkSubtract, HotkeyLabel = "Num −",
                Apply = (f, _) => repkit.Apply(f, f.Ctx.Pawn),
                Restore = (f, _) => repkit.Restore(f, f.Ctx.Pawn),
            },
            new Cheat
            {
                Id = "damage", Label = "Dégâts infligés", Category = "Combat",
                Description = "Multiplie tous les dégâts que tu infliges (×100 : presque tout tombe en un coup).",
                HotkeyVk = VkNumpad0, HotkeyLabel = "Num 0",
                HasValue = true, Min = 1, Max = 100, Step = 1, ValueFormat = "×{0:0}", Value = 10,
                Apply = (f, c) =>
                {
                    if (f.UE.Resolve(f.Ctx.Pawn, "DamageCauserData.DamageDealtMultiplier.Value") is not { } r) return false;
                    damageDealt.Apply(f, f.Ctx.Pawn, r.Container + (ulong)r.Prop.Offset, o => o * (float)c.Value);
                    return true;
                },
                Restore = (f, _) => damageDealt.Restore(f, o => f.UE.IsA(f.UE.ClassOf(o), "OakCharacter")),
            },
            new Cheat
            {
                Id = "firerate", Label = "Cadence de tir", Category = "Combat",
                Description = "Multiplie la cadence de tir de l'arme en main.",
                HotkeyVk = VkDivide, HotkeyLabel = "Num /",
                HasValue = true, Min = 1, Max = 5, Step = 0.1, ValueFormat = "×{0:0.0}", Value = 2,
                Apply = (f, c) => ForBehaviors(f, BehaviorKind.Fire, (b, cls) =>
                    ScaleAttribute(f, fireRate, b, cls, "firerate", o => o * (float)c.Value)),
                Restore = (f, _) => fireRate.Restore(f, o => IsBehavior(f, o)),
            },
            new Cheat
            {
                Id = "accuracy", Label = "Précision parfaite", Category = "Combat",
                Description = "Aucune dispersion des tirs et aucun balancement de visée.",
                HotkeyVk = VkMultiply, HotkeyLabel = "Num *",
                Apply = (f, _) =>
                {
                    bool fire = ForBehaviors(f, BehaviorKind.Fire, (b, cls) =>
                    {
                        ScaleAttribute(f, accuracy, b, cls, "spread", _ => 0f);
                        ScaleAttribute(f, accuracy, b, cls, "accuracyimpulse", _ => 0f);
                    });
                    ForBehaviors(f, BehaviorKind.Sway, (b, cls) =>
                    {
                        ScaleAttribute(f, accuracy, b, cls, "scale", _ => 0f);
                        ScaleAttribute(f, accuracy, b, cls, "ZoomScale", _ => 0f);
                    });
                    return fire;
                },
                Restore = (f, _) => accuracy.Restore(f, o => IsBehavior(f, o)),
            },
            new Cheat
            {
                Id = "ammo", Label = "Munitions infinies", Category = "Combat",
                Description = "Chargeur toujours plein (plus besoin de recharger) et pas de surchauffe.",
                HotkeyVk = VkNumpad0 + 2, HotkeyLabel = "Num 2",
                Apply = ApplyAmmo,
            },
            new Cheat
            {
                Id = "cooldowns", Label = "Compétence d'action sans recharge", Category = "Combat",
                Description = "La compétence d'action est prête dès qu'elle se termine.",
                HotkeyVk = VkNumpad0 + 3, HotkeyLabel = "Num 3",
                Apply = (f, _) => RefillPools(f, n => n.Contains("ActionSkill", StringComparison.OrdinalIgnoreCase)
                                                     && n.EndsWith("Cooldown", StringComparison.OrdinalIgnoreCase)),
            },
            Scaled("speed", "Vitesse de déplacement", "Mouvement", "Multiplie la vitesse de course et de sprint.",
                ctx => ctx.Pawn, 1, 5, 2, 4, "×{0:0.0}", "CharacterMovement.MaxWalkSpeed"),
            Scaled("jump", "Super saut", "Mouvement", "Multiplie la hauteur des sauts.",
                ctx => ctx.Pawn, 1, 5, 2, 5, "×{0:0.0}", "CharacterMovement.JumpZVelocity"),
            Scaled("gravity", "Gravité réduite", "Mouvement", "Réduit la gravité appliquée à ton personnage.",
                ctx => ctx.Pawn, 0.1, 1, 0.4, 6, "×{0:0.00}", "CharacterMovement.GravityScale"),
            new Cheat
            {
                Id = "fly", Label = "Vol", Category = "Mouvement",
                Description = "Mode vol : avance dans la direction où tu regardes. Désactive pour retomber.",
                HotkeyVk = VkNumpad0 + 7, HotkeyLabel = "Num 7",
                Apply = ApplyFly, Restore = RestoreFly,
            },
            new Cheat
            {
                Id = "energy", Label = "Énergie de mouvement infinie", Category = "Mouvement",
                Description = "Double saut, vol plané et dash sans limite d'énergie.",
                HotkeyVk = VkNumpad0 + 9, HotkeyLabel = "Num 9",
                Apply = (f, _) => RefillPools(f, n => n == "Vault_Power"),
            },
            Scaled("gamespeed", "Vitesse du jeu", "Monde", "Ralentit (ou accélère) tout le jeu, comme un bullet time.",
                ctx => ctx.World, 0.1, 3, 0.5, 8, "×{0:0.00}", "PersistentLevel.WorldSettings.TimeDilation"),
            Currency("cash", "Argent infini", "Cash", "Garde ton argent à 999 999 999 $."),
            Currency("eridium", "Éridium infini", "eridium", "Garde ton éridium à 999 999 999."),
        ];
    }

    static Cheat Scaled(string id, string label, string category, string description, Func<GameContext, ulong> root,
                        double min, double max, double initial, int numpad, string format, params string[] paths)
    {
        var props = paths.Select(p => new ScaledProperty(p)).ToList();
        return new Cheat
        {
            Id = id, Label = label, Category = category, Description = description,
            HotkeyVk = VkNumpad0 + numpad, HotkeyLabel = $"Num {numpad}",
            HasValue = true, Min = min, Max = max, Step = max <= 1 ? 0.05 : 0.1, ValueFormat = format, Value = initial,
            Apply = (f, c) =>
            {
                bool any = false;
                foreach (var p in props) any |= p.Apply(f, root(f.Ctx), c.Value);
                return any;
            },
            Restore = (f, _) =>
            {
                foreach (var p in props) p.Restore(f, root(f.Ctx));
            },
        };
    }

    static Cheat Currency(string id, string label, string currency, string description) => new()
    {
        Id = id, Label = label, Category = "Économie", Description = description,
        Apply = (f, _) =>
        {
            ulong a = Bl4Game.CurrencyAmount(f, currency);
            if (a == 0) return false;
            if (f.Mem.Read<ulong>(a) < MoneyTarget) f.Mem.Write(a, MoneyTarget);
            return true;
        },
    };

    static bool RefillPools(TrainerFrame f, Func<string, bool> match)
    {
        var pools = Bl4Game.Pools(f);
        foreach (var p in pools)
            if (match(p.Name)) Bl4Game.Refill(f, p);
        return pools.Count > 0;
    }

    // ---------------------------------------------------------------- comportements d'armes

    enum BehaviorKind { Other, AmmoPool, Heat, Fire, Sway }

    static readonly ConditionalWeakTable<UnrealRuntime, Dictionary<ulong, BehaviorKind>> BehaviorKinds = new();

    static BehaviorKind KindOf(TrainerFrame f, ulong cls)
    {
        var kinds = BehaviorKinds.GetOrCreateValue(f.UE);
        if (kinds.TryGetValue(cls, out var kind)) return kind;
        kind = f.UE.IsA(cls, "WeaponBehavior_AmmoPool") ? BehaviorKind.AmmoPool
             : f.UE.IsA(cls, "WeaponBehavior_Heat") ? BehaviorKind.Heat
             : f.UE.IsA(cls, "WeaponBehavior_Fire") ? BehaviorKind.Fire
             : f.UE.IsA(cls, "WeaponBehavior_Sway") ? BehaviorKind.Sway
             : BehaviorKind.Other;
        kinds[cls] = kind;
        return kind;
    }

    /// <summary>Applique une action à chaque comportement d'un type donné des armes en main. Faux si le personnage n'a pas d'armes.</summary>
    static bool ForBehaviors(TrainerFrame f, BehaviorKind wanted, Action<ulong, ulong> action)
    {
        if (f.UE.Resolve(f.Ctx.Pawn, "ActiveWeapons.Slots") is null) return false;
        foreach (var weapon in Bl4Game.ActiveWeapons(f))
            foreach (var b in Bl4Game.Behaviors(f, weapon))
            {
                ulong cls = f.UE.ClassOf(b);
                if (KindOf(f, cls) == wanted) action(b, cls);
            }
        return true;
    }

    static bool IsBehavior(TrainerFrame f, ulong obj) =>
        ProcessMemory.IsValidPtr(obj) && f.UE.ClassNameOf(obj).StartsWith("WeaponBehavior", StringComparison.Ordinal);

    /// <summary>Transforme la valeur (Value) d'un attribut GbxAttributeFloat d'un comportement.</summary>
    static void ScaleAttribute(TrainerFrame f, AttributeTracker tracker, ulong behavior, ulong cls, string attribute, Func<float, float> transform)
    {
        var p = f.UE.FindProperty(cls, attribute);
        if (p is null || p.Type != "StructProperty") return;
        int value = f.UE.FindProperty(f.UE.Type("GbxAttributeFloat"), "Value")?.Offset ?? 4;
        tracker.Apply(f, behavior, behavior + (ulong)(p.Offset + value), transform);
    }

    static bool ApplyAmmo(TrainerFrame f, Cheat c)
    {
        if (f.UE.Resolve(f.Ctx.Pawn, "ActiveWeapons.Slots") is null) return false;
        int intValue = f.UE.FindProperty(f.UE.Type("GbxAttributeInteger"), "Value")?.Offset ?? 4;
        foreach (var weapon in Bl4Game.ActiveWeapons(f))
        {
            foreach (var b in Bl4Game.Behaviors(f, weapon))
            {
                ulong cls = f.UE.ClassOf(b);
                var kind = KindOf(f, cls);

                if (kind == BehaviorKind.AmmoPool)
                {
                    var maxProp = f.UE.FindProperty(cls, "MaxLoadedAmmo");
                    var loaded = f.UE.FindProperty(cls, "LoadedAmmo");
                    if (maxProp is null || loaded is null) continue;
                    int max = f.Mem.Read<int>(b + (ulong)(maxProp.Offset + intValue));
                    if (max <= 0) continue;
                    if (f.Mem.Read<int>(b + (ulong)loaded.Offset) < max) f.Mem.Write(b + (ulong)loaded.Offset, max);
                    if (f.UE.FindProperty(cls, "ServerSyncedLoadedAmmo") is { } synced) f.Mem.Write(b + (ulong)synced.Offset, max);
                }
                else if (kind == BehaviorKind.Heat && f.UE.FindProperty(cls, "Heat") is { } heat)
                {
                    if (f.Mem.Read<float>(b + (ulong)heat.Offset) > 0) f.Mem.Write(b + (ulong)heat.Offset, 0f);
                }
            }
        }
        return true;
    }

    // ---------------------------------------------------------------- vol

    const byte MoveFalling = 3, MoveFlying = 5;

    static bool ApplyFly(TrainerFrame f, Cheat c)
    {
        if (f.UE.Resolve(f.Ctx.Pawn, "CharacterMovement.MovementMode") is not { } mode) return false;
        if (f.UE.Resolve(f.Ctx.Pawn, "CharacterMovement.bCheatFlying") is { } cheat) f.UE.WriteValue(cheat.Container, cheat.Prop, "true");
        ulong a = mode.Container + (ulong)mode.Prop.Offset;
        if (f.Mem.Read<byte>(a) != MoveFlying) f.Mem.Write(a, MoveFlying);
        return true;
    }

    static void RestoreFly(TrainerFrame f, Cheat c)
    {
        if (f.UE.Resolve(f.Ctx.Pawn, "CharacterMovement.bCheatFlying") is { } cheat) f.UE.WriteValue(cheat.Container, cheat.Prop, "false");
        if (f.UE.Resolve(f.Ctx.Pawn, "CharacterMovement.MovementMode") is not { } mode) return;
        ulong a = mode.Container + (ulong)mode.Prop.Offset;
        if (f.Mem.Read<byte>(a) == MoveFlying) f.Mem.Write(a, MoveFalling);
    }
}

/// <summary>
/// Transforme des valeurs float éparpillées (attributs d'armes, du personnage…) en mémorisant l'original de chacune.
/// Si le jeu recalcule une valeur lui-même, la nouvelle valeur devient l'original (pas d'effet cumulé).
/// </summary>
sealed class AttributeTracker
{
    readonly Dictionary<ulong, (ulong Owner, float Original, float Written)> _state = [];

    public void Apply(TrainerFrame f, ulong owner, ulong valueAddress, Func<float, float> transform)
    {
        float cur = f.Mem.Read<float>(valueAddress);
        if (!_state.TryGetValue(valueAddress, out var s) || !Near(cur, s.Written)) s = (owner, cur, cur);
        float target = transform(s.Original);
        if (!Near(cur, target)) f.Mem.Write(valueAddress, target);
        _state[valueAddress] = (owner, s.Original, target);
    }

    /// <summary>Remet les originaux, seulement là où l'objet existe encore et porte toujours notre valeur.</summary>
    public void Restore(TrainerFrame f, Func<ulong, bool> ownerStillValid)
    {
        foreach (var (address, s) in _state)
            if (ownerStillValid(s.Owner) && Near(f.Mem.Read<float>(address), s.Written)) f.Mem.Write(address, s.Original);
        _state.Clear();
    }

    static bool Near(float a, float b) => Math.Abs(a - b) <= 1e-4f * Math.Max(1f, Math.Abs(b));
}

/// <summary>Force un GbxAttributeFloat (Value et BaseValue) et restaure l'original ensuite.</summary>
sealed class AttributeOverride(string path, float value)
{
    ulong _addr;
    float _origValue, _origBase;
    bool _active;

    (int Value, int Base) Offsets(UnrealRuntime ue)
    {
        ulong t = ue.Type("GbxAttributeFloat");
        return (ue.FindProperty(t, "Value")?.Offset ?? 4, ue.FindProperty(t, "BaseValue")?.Offset ?? 8);
    }

    public bool Apply(TrainerFrame f, ulong root)
    {
        if (f.UE.Resolve(root, path) is not { } r || r.Prop.Type != "StructProperty") return false;
        ulong a = r.Container + (ulong)r.Prop.Offset;
        var (vo, bo) = Offsets(f.UE);
        if (!_active || a != _addr)
        {
            _addr = a;
            _origValue = f.Mem.Read<float>(a + (ulong)vo);
            _origBase = f.Mem.Read<float>(a + (ulong)bo);
            // Valeur déjà forcée (ex. appli fermée brutalement) : on restaurera la valeur neutre.
            if (_origValue == value) _origValue = 1f;
            if (_origBase == value) _origBase = 1f;
            _active = true;
        }
        f.Mem.Write(a + (ulong)vo, value);
        f.Mem.Write(a + (ulong)bo, value);
        return true;
    }

    public void Restore(TrainerFrame f, ulong root)
    {
        if (!_active) return;
        _active = false;
        if (f.UE.Resolve(root, path) is not { } r) return;
        ulong a = r.Container + (ulong)r.Prop.Offset;
        if (a != _addr) return;
        var (vo, bo) = Offsets(f.UE);
        f.Mem.Write(a + (ulong)vo, _origValue);
        f.Mem.Write(a + (ulong)bo, _origBase);
    }
}
