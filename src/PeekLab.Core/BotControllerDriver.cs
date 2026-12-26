using BotControllerApi;
using CounterStrikeSharp.API;
using PeekLab.Api;
using PeekLab.Domain;

namespace PeekLab.Core;

internal sealed class BotControllerDriver(IBotControllerApi api) : IBotDriver
{
    // Shorter than one shot cycle of any weapon, so one press is one bullet.
    private const int TriggerMs = 50;
    private const int CrouchMs = 24 * 60 * 60 * 1000;

    private readonly Dictionary<int, (long Lock, long View, long Move, long Duck)> _tokens = [];

    public bool Attach(int slot, float pitch, float yaw, Stance stance)
    {
        Release(slot);
        var t = (Lock: api.AcquireLock(slot, LockKind.All), View: api.StartViewControl(slot, pitch, yaw),
            Move: api.StartUsercmdMovement(slot, 0, 0),
            Duck: stance == Stance.Crouch ? Crouch(slot) : 0);
        _tokens[slot] = t;
        if (t.Lock >= 0 && t.View >= 0 && t.Move >= 0 && t.Duck >= 0) return true;
        Release(slot);
        return false;
    }

    public bool Apply(int slot, in BotOutput output)
    {
        if (!_tokens.TryGetValue(slot, out var t)) return false;
        var ok = api.UpdateViewControl(slot, t.View, output.Pitch, output.Yaw)
            && api.UpdateUsercmdMovement(slot, t.Move, output.Forward, output.Left);
        if (output.Crouch != t.Duck > 0)
        {
            if (!output.Crouch) api.CancelUsercmdInjection(slot, t.Duck);
            t.Duck = output.Crouch ? Crouch(slot) : 0;
            _tokens[slot] = t;
            ok &= t.Duck >= 0;
        }
        return ok && (!output.Fire || api.InjectUsercmd(slot, (ulong)PlayerButtons.Attack, TriggerMs) >= 0);
    }

    private long Crouch(int slot) => api.InjectUsercmd(slot, (ulong)PlayerButtons.Duck, CrouchMs);

    public void Release(int slot)
    {
        if (!_tokens.Remove(slot, out var t)) return;
        if (t.Duck > 0) api.CancelUsercmdInjection(slot, t.Duck);
        if (t.Move >= 0) api.CancelUsercmdMovement(slot, t.Move);
        if (t.View >= 0) api.StopViewControl(slot, t.View);
        if (t.Lock >= 0) api.ReleaseLock(slot, t.Lock);
    }

    public void Forget() => _tokens.Clear();

    public void ReleaseAll()
    {
        foreach (var slot in _tokens.Keys.ToList()) Release(slot);
    }
}
