namespace BL4Trainer.Core.Live;

/// <summary>Chaîne d'objets du joueur local, relue à chaque tick (elle change au chargement d'une zone, à la mort…).</summary>
public sealed class GameContext
{
    public ulong Engine { get; init; }
    public ulong GameInstance { get; init; }
    public ulong LocalPlayer { get; init; }
    public ulong Controller { get; init; }
    public ulong Pawn { get; init; }
    public ulong PlayerState { get; init; }
    public ulong World { get; init; }
    public ulong GameState { get; init; }
    /// <summary>Nombre de joueurs dans la partie (GameState.PlayerArray).</summary>
    public int PlayerCount { get; init; }

    public bool InWorld => Pawn != 0;
    public bool IsMultiplayer => PlayerCount > 1;
}

/// <summary>Connexion au processus du jeu + réflexion Unreal.</summary>
public sealed class LiveSession : IDisposable
{
    public ProcessMemory Mem { get; }
    public UnrealRuntime UE { get; }
    ulong _engine;

    LiveSession(ProcessMemory mem, UnrealRuntime ue)
    {
        Mem = mem;
        UE = ue;
    }

    public static LiveSession Attach(Action<string>? log = null)
    {
        var mem = ProcessMemory.Open(out var error) ?? throw new InvalidOperationException(error);
        try
        {
            log?.Invoke($"Processus : {Path.GetFileName(mem.ModulePath)} (PID {mem.Pid}), base 0x{mem.ModuleBase:X}");
            return new LiveSession(mem, UnrealRuntime.Attach(mem, log));
        }
        catch
        {
            mem.Dispose();
            throw;
        }
    }

    public bool IsAlive => !Mem.HasExited;

    public GameContext Refresh()
    {
        if (_engine == 0 || !UE.IsA(UE.ClassOf(_engine), "GameEngine"))
            _engine = UE.InstancesOf("GameEngine").FirstOrDefault();
        if (_engine == 0) return new GameContext();

        ulong gi = UE.GetObject(_engine, "GameInstance");
        ulong lp = FirstElement(gi, "LocalPlayers");
        ulong pc = UE.GetObject(lp, "PlayerController");
        ulong pawn = UE.GetObject(pc, "Pawn");
        ulong world = 0;
        for (ulong o = UE.OuterOf(pc); ProcessMemory.IsValidPtr(o) && world == 0; o = UE.OuterOf(o))
            if (UE.IsA(UE.ClassOf(o), "World")) world = o;
        ulong gs = UE.GetObject(world, "GameState");

        return new GameContext
        {
            Engine = _engine,
            GameInstance = gi,
            LocalPlayer = lp,
            Controller = pc,
            Pawn = pawn,
            PlayerState = UE.GetObject(pc, "PlayerState"),
            World = world,
            GameState = gs,
            PlayerCount = ArrayCount(gs, "PlayerArray"),
        };
    }

    public ulong FirstElement(ulong obj, string arrayProp)
    {
        if (!ProcessMemory.IsValidPtr(obj)) return 0;
        var p = UE.FindProperty(UE.ClassOf(obj), arrayProp);
        if (p is null || p.Type != "ArrayProperty") return 0;
        ulong a = obj + (ulong)p.Offset;
        if (Mem.Read<int>(a + 8) <= 0) return 0;
        ulong first = Mem.Ptr(Mem.Ptr(a));
        return ProcessMemory.IsValidPtr(first) ? first : 0;
    }

    public int ArrayCount(ulong obj, string arrayProp)
    {
        if (!ProcessMemory.IsValidPtr(obj)) return 0;
        var p = UE.FindProperty(UE.ClassOf(obj), arrayProp);
        return p is { Type: "ArrayProperty" } ? Mem.Read<int>(obj + (ulong)p.Offset + 8) : 0;
    }

    public void Dispose() => Mem.Dispose();
}
