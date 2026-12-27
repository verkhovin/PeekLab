using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;

namespace PeekLab.Core;

/// <summary>
/// Keeps the right number of bots on the server. Bots are reused between reps, because adding one takes about a second.
/// </summary>
internal sealed class BotPool(int humanSlot)
{
    // CS2 needs a moment to carry out bot commands.
    private const double Pause = 0.5;
    private static readonly string[] Cvars = ["bot_quota_mode", "bot_join_team", "bot_join_after_player", "bot_quota"];

    private readonly Dictionary<string, string> _before = [];
    private double _waitUntil;

    private int _size;

    /// <summary>
    /// At least this many bots, or null while they are still joining or leaving. The pool never gets smaller
    /// during a session, so a rep with fewer bots than the last one does not have to wait.
    /// </summary>
    public IReadOnlyList<CCSPlayerController>? Take(int count, CsTeam team, double now)
    {
        _size = count = Math.Max(count, _size);
        if (now < _waitUntil) return null;
        var others = Game.Bots().Where(b => b.Slot != humanSlot).ToList();
        var good = others.Where(b => b.Team == team).ToList();
        if (good.Count == count && others.Count == count) return good;

        SaveCvars();
        _waitUntil = now + Pause;
        var extra = others.Where(b => b.Team != team).Concat(good.Skip(count)).ToList();
        var all = Game.Bots().Count();
        if (extra.Count > 0) Kick(extra, all - extra.Count);
        else
        {
            Game.AllowTeam(team, count);
            Server.ExecuteCommand("bot_quota_mode normal");
            Server.ExecuteCommand("bot_join_after_player 0");
            Server.ExecuteCommand($"bot_join_team {(team == CsTeam.CounterTerrorist ? "ct" : "t")}");
            Server.ExecuteCommand($"bot_quota {all + count - good.Count}");
        }
        return null;
    }

    /// <summary>Removes our bots and puts the bot settings back.</summary>
    public void Clear()
    {
        if (_before.Count == 0) return;
        var bots = Game.Bots().ToList();
        var ours = bots.Where(b => b.Slot != humanSlot).ToList();
        Kick(ours, bots.Count - ours.Count);
        Restore();
    }

    /// <summary>Puts the bot settings back as they were before the first change.</summary>
    public void Restore()
    {
        foreach (var name in Cvars)
            if (_before.TryGetValue(name, out var value)) Server.ExecuteCommand($"{name} {value}");
        _before.Clear();
    }

    // The quota goes down first, or the server replaces every kicked bot.
    private static void Kick(IEnumerable<CCSPlayerController> bots, int quota)
    {
        Server.ExecuteCommand($"bot_quota {quota}");
        foreach (var bot in bots) Server.ExecuteCommand($"kickid {bot.UserId}");
    }

    private void SaveCvars()
    {
        if (_before.Count > 0) return;
        foreach (var name in Cvars)
            if (Game.ReadCvar(name) is { } value) _before[name] = value;
    }
}
