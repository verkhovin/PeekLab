namespace PeekLab.Domain;

public enum SessionState { Idle, Loading, Countdown, Live, Result }

/// <summary>The order and timing of a session. Stopping is a move to Idle from any state.</summary>
public sealed class SessionMachine
{
    public const double CountdownSeconds = 0.5, ResultSeconds = 0.4, LoadingTimeout = 10;

    private double _enteredAt;

    public SessionState State { get; private set; }

    /// <summary>Raised after each change, with the old and the new state.</summary>
    public event Action<SessionState, SessionState>? Changed;

    /// <summary>Starts a rep: the first one, the next one, or a restart of the current one.</summary>
    public void Load(double now) => Go(SessionState.Loading, now);

    /// <param name="sameArena">Skips the countdown when the player already knows the arena.</param>
    public void Loaded(double now, bool sameArena)
    {
        if (State == SessionState.Loading) Go(sameArena ? SessionState.Live : SessionState.Countdown, now);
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
        var passed = now - _enteredAt;
        if (State == SessionState.Countdown && passed >= CountdownSeconds) Go(SessionState.Live, now);
        else if (State == SessionState.Result && passed >= ResultSeconds) Go(SessionState.Loading, now);
        return State != SessionState.Loading || now - _enteredAt < LoadingTimeout;
    }

    private void Go(SessionState next, double now)
    {
        var old = State;
        (State, _enteredAt) = (next, now);
        Changed?.Invoke(old, next);
    }
}
