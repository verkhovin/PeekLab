namespace PeekLab.Domain;

public enum SessionState { Idle, Loading, Ready, Live, Result }

/// <summary>The order and timing of a session. Stopping is a move to Idle from any state.</summary>
public sealed class SessionMachine
{
    public const double ResultSeconds = 0.4, LoadingTimeout = 10;

    private double _enteredAt;

    public SessionState State { get; private set; }

    /// <summary>Raised after each change, with the old and the new state.</summary>
    public event Action<SessionState, SessionState>? Changed;

    /// <summary>Starts a rep: the first one, the next one, or a restart of the current one.</summary>
    public void Load(double now) => Go(SessionState.Loading, now);

    /// <summary>Everybody is in place. The rep now waits for the player, for as long as they like.</summary>
    public void Loaded(double now)
    {
        if (State == SessionState.Loading) Go(SessionState.Ready, now);
    }

    public void Begin(double now)
    {
        if (State == SessionState.Ready) Go(SessionState.Live, now);
    }

    /// <summary>Returns false when no rep is live, for example because it has already ended.</summary>
    public bool EndRep(double now)
    {
        if (State != SessionState.Live) return false;
        Go(SessionState.Result, now);
        return true;
    }

    public void Stop(double now)
    {
        if (State != SessionState.Idle) Go(SessionState.Idle, now);
    }

    /// <summary>Returns false when loading takes too long.</summary>
    public bool Tick(double now)
    {
        if (State == SessionState.Result && now - _enteredAt >= ResultSeconds) Go(SessionState.Loading, now);
        return State != SessionState.Loading || now - _enteredAt < LoadingTimeout;
    }

    private void Go(SessionState next, double now)
    {
        var old = State;
        (State, _enteredAt) = (next, now);
        Changed?.Invoke(old, next);
    }
}
