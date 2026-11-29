using System.Globalization;

namespace BL4Trainer.Core.Live;

public enum TrainerState { NotRunning, Connecting, Menu, InGame, PausedCoop, Error }

/// <summary>Ce que voit une triche à chaque tick.</summary>
public sealed class TrainerFrame(LiveSession session, GameContext ctx)
{
    public LiveSession S { get; } = session;
    public UnrealRuntime UE => S.UE;
    public ProcessMemory Mem => S.Mem;
    public GameContext Ctx { get; } = ctx;
}

/// <summary>Une triche : activable, avec éventuellement une valeur (multiplicateur…).</summary>
public sealed class Cheat
{
    public required string Id { get; init; }
    public required string Label { get; init; }
    public required string Category { get; init; }
    public string Description { get; init; } = "";
    public int HotkeyVk { get; init; }
    public string HotkeyLabel { get; init; } = "";

    public bool HasValue { get; init; }
    public double Min { get; init; } = 1;
    public double Max { get; init; } = 1;
    public double Step { get; init; } = 0.1;
    public string ValueFormat { get; init; } = "×{0:0.0}";

    public volatile bool Enabled;
    double _value = 1;
    public double Value { get => Volatile.Read(ref _value); set => Volatile.Write(ref _value, Math.Clamp(value, Min, Max)); }
    /// <summary>Null si la triche fonctionne ; sinon la raison (ex. « valeur introuvable »).</summary>
    public string? Problem { get; internal set; }

    public string FormatValue() => string.Format(CultureInfo.CurrentCulture, ValueFormat, Value);

    internal Func<TrainerFrame, Cheat, bool> Apply { get; init; } = (_, _) => false;
    internal Action<TrainerFrame, Cheat>? Restore { get; init; }
    internal bool WasActive;
}

/// <summary>
/// Boucle du trainer : se connecte au jeu quand il tourne, relit la chaîne du joueur et applique les triches ~10 fois par seconde.
/// Solo uniquement : tout est suspendu (et restauré) dès qu'un autre joueur est dans la partie.
/// </summary>
public sealed class Trainer : IDisposable
{
    readonly Thread _thread;
    volatile bool _stop;
    LiveSession? _session;
    GameContext? _lastCtx;

    public IReadOnlyList<Cheat> Cheats { get; }
    public TrainerState State { get; private set; } = TrainerState.NotRunning;
    public string Status { get; private set; } = "Jeu non lancé";
    public string Details { get; private set; } = "";

    public Trainer()
    {
        Cheats = Bl4Cheats.Build();
        _thread = new Thread(Loop) { IsBackground = true, Name = "BL4 Trainer" };
        _thread.Start();
    }

    void Loop()
    {
        while (!_stop)
        {
            int delay = 100;
            try { delay = Step(); }
            catch (Exception ex)
            {
                SetState(TrainerState.Error, "Erreur : " + ex.Message);
                if (_session is { IsAlive: false }) DropSession();
                delay = 2000;
            }
            for (int waited = 0; waited < delay && !_stop; waited += 50) Thread.Sleep(50);
        }
        try { RestoreAll(); } catch { }
        DropSession();
    }

    int Step()
    {
        if (_session is null || !_session.IsAlive)
        {
            DropSession();
            if (!GameProcess.IsRunning()) { SetState(TrainerState.NotRunning, "Jeu non lancé", ""); return 1500; }
            SetState(TrainerState.Connecting, "Connexion au jeu…", "Analyse de la mémoire du jeu (quelques secondes).");
            try { _session = LiveSession.Attach(); }
            catch (Exception ex)
            {
                SetState(TrainerState.Error, "Connexion impossible pour l'instant", ex.Message + " Nouvel essai dans 5 s.");
                return 5000;
            }
        }

        var ctx = _session.Refresh();
        _lastCtx = ctx;
        if (!ctx.InWorld)
        {
            RestoreAll();
            SetState(TrainerState.Menu, "Connecté : en attente d'une partie", "Charge ton personnage pour activer les triches.");
            return 500;
        }
        if (ctx.IsMultiplayer)
        {
            RestoreAll();
            SetState(TrainerState.PausedCoop, $"Coop détectée ({ctx.PlayerCount} joueurs) : trainer en pause",
                "Les triches ne s'appliquent qu'en solo, pour ne pas gâcher la partie des autres.");
            return 500;
        }

        var ue = _session.UE;
        SetState(TrainerState.InGame, "En jeu", $"{ue.ClassNameOf(ctx.Pawn)} · {ue.NameOf(ctx.World)}");
        var frame = new TrainerFrame(_session, ctx);
        foreach (var c in Cheats)
        {
            if (c.Enabled)
            {
                bool ok;
                try { ok = c.Apply(frame, c); }
                catch (Exception ex) { ok = false; c.Problem = ex.Message; }
                if (ok) c.Problem = null;
                else c.Problem ??= "Valeur introuvable dans cette version du jeu.";
                c.WasActive = true;
            }
            else if (c.WasActive)
            {
                try { c.Restore?.Invoke(frame, c); } catch { }
                c.WasActive = false;
                c.Problem = null;
            }
        }
        return 100;
    }

    void RestoreAll()
    {
        if (_session is null || _lastCtx is not { InWorld: true } ctx || !_session.IsAlive) return;
        var frame = new TrainerFrame(_session, ctx);
        foreach (var c in Cheats.Where(c => c.WasActive))
        {
            try { c.Restore?.Invoke(frame, c); } catch { }
            c.WasActive = false;
        }
    }

    void DropSession()
    {
        _session?.Dispose();
        _session = null;
        _lastCtx = null;
        foreach (var c in Cheats) c.WasActive = false;
    }

    void SetState(TrainerState state, string status, string? details = null)
    {
        State = state;
        Status = status;
        if (details is not null) Details = details;
    }

    public void Dispose()
    {
        _stop = true;
        _thread.Join(3000);
    }
}

/// <summary>
/// Multiplie une propriété float/double en suivant les changements faits par le jeu lui-même
/// (ex. la vitesse max qui change quand on sprinte) : la valeur d'origine est réajustée à chaque fois.
/// </summary>
sealed class ScaledProperty(string path)
{
    ulong _addr;
    double _original, _written;
    bool _active;

    public bool Apply(TrainerFrame f, ulong root, double factor)
    {
        if (f.UE.Resolve(root, path) is not { } r || r.Prop.Type is not ("FloatProperty" or "DoubleProperty")) return false;
        ulong addr = r.Container + (ulong)r.Prop.Offset;
        bool dbl = r.Prop.Type == "DoubleProperty";
        double cur = dbl ? f.Mem.Read<double>(addr) : f.Mem.Read<float>(addr);
        if (!_active || addr != _addr || Math.Abs(cur - _written) > 1e-3 * Math.Max(1, Math.Abs(_written)))
        {
            _original = cur;
            _addr = addr;
            _active = true;
        }
        double target = _original * factor;
        if (dbl) f.Mem.Write(addr, target);
        else { f.Mem.Write(addr, (float)target); target = (float)target; }
        _written = target;
        return true;
    }

    public void Restore(TrainerFrame f, ulong root)
    {
        if (!_active) return;
        _active = false;
        if (f.UE.Resolve(root, path) is not { } r) return;
        ulong addr = r.Container + (ulong)r.Prop.Offset;
        if (addr != _addr) return;                       // autre objet (respawn, changement de zone) : rien à restaurer
        bool dbl = r.Prop.Type == "DoubleProperty";
        double cur = dbl ? f.Mem.Read<double>(addr) : f.Mem.Read<float>(addr);
        if (Math.Abs(cur - _written) > 1e-3 * Math.Max(1, Math.Abs(_written))) return;   // le jeu l'a déjà changée
        if (dbl) f.Mem.Write(addr, _original); else f.Mem.Write(addr, (float)_original);
    }
}
