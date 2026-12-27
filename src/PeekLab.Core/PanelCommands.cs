using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;
using Microsoft.Extensions.Logging;
using PeekLab.Api;
using PeekLab.Domain;

namespace PeekLab.Core;

/// <summary>What the control panel can do. It uses the same methods as the chat commands.</summary>
public sealed partial class PeekLabPlugin
{
    private static readonly TimeSpan QuitAfter = TimeSpan.FromSeconds(15);

    private PanelLink? _link;
    private int _linkSeen, _linkTick;
    private string _stateSent = "";
    private bool _quitting;

    private void TickLink()
    {
        if (_link is null || _quitting) return;
        if (_link.LostFor > QuitAfter)
        {
            // The backend stops its server when it closes. If it crashed, nobody else would.
            Logger.LogWarning("The control panel is gone, so the server stops");
            _quitting = true;
            Server.ExecuteCommand("quit");
            return;
        }
        while (_link.TryRead(out var message)) Handle(message);
        if (_link.Connections != _linkSeen) (_linkSeen, _stateSent) = (_link.Connections, "");
        else if (++_linkTick % 8 != 0) return;
        SendState();
    }

    private void Handle(ToPlugin message)
    {
        if (message.Content is { } content) Use(content);
        if (message.Ratings is { } ratings) Use(ratings);
        if (message.Command is not { } command) return;
        string? error;
        try { error = Run(command); }
        catch (Exception e)
        {
            Logger.LogError(e, "A command from the control panel failed");
            error = $"Error: {e.Message} Details are in the server log.";
            Fail(error);
        }
        // The panel must see the result of a command together with its reply.
        SendState();
        _link!.Send(new(Reply: new(command.Id, error)));
    }

    private void Use(PluginContent content)
    {
        var sets = content.Sets.Select((text, i) => ArenaLoader.Parse($"arena set {i + 1} of the control panel", text)).ToList();
        var presets = content.Presets.Select((text, i) => Preset.Parse($"preset {i + 1} of the control panel", text)).ToList();
        foreach (var issue in sets.SelectMany(s => s.Issues).Concat(presets.SelectMany(p => p.Issues)).Where(i => i.IsError))
            Logger.LogError("{Issue}", issue.ToString());
        _content = new(sets.Select(s => s.Set).OfType<ArenaSet>().ToList(), []);
        _presets = presets.Select(p => p.Preset).OfType<Preset>().ToList();
        Logger.LogInformation("The control panel sent {Sets} arena sets and {Presets} presets", _content.Sets.Count, _presets.Count);
    }

    private void Use(PluginRatings ratings)
    {
        var (rules, issues) = RatingRules.Parse("the rating rules of the control panel", ratings.Rules);
        foreach (var issue in issues.Where(i => i.IsError)) Logger.LogError("{Issue}", issue.ToString());
        _ratings.Open(rules, ratings.Modes);
    }

    private string? Run(PanelCommand command)
    {
        if (command.Action == PanelAction.Start)
        {
            if (command.Start is not { } start) return "The request has no practice in it.";
            return PanelPlayer() is { } slot ? Start(slot, start.Mode, start.Arenas, new(start.Preset, start.Settings)) : "Join the server first.";
        }
        if (command.Action == PanelAction.Map) return ChangeMap(command.Name ?? "");
        if (_session is not { } session) return "No practice is running.";
        switch (command.Action)
        {
            case PanelAction.Stop: Stop("the player stopped it"); return null;
            case PanelAction.Next: session.Skip(1); return null;
            case PanelAction.Prev: session.Skip(-1); return null;
            case PanelAction.Restart: session.Restart(); return null;
            case PanelAction.Repeat: return Repeat(session, $"{command.Times ?? 0}");
            case PanelAction.Set: return Change(session.Slot, command.Name ?? "", command.Value ?? "");
            case PanelAction.Reset: return Reset(session.Slot, command.Name);
            case PanelAction.Preset: return UsePreset(session.Slot, command.Name);
            default: return "The server has another version of PeekLab. Right-click the PeekLab icon by the clock and choose Repair.";
        }
    }

    /// <summary>Everybody stays connected and loads the new map.</summary>
    private string? ChangeMap(string map)
    {
        // The name becomes part of a command, so nothing but a plain name may pass.
        if (!ArenaLoader.IsId(map) || !Server.IsMapValid(map)) return $"The map {map} is not on this server.";
        Stop("the map changes");
        // The answer to the panel goes first.
        AddTimer(0.2f, () => Server.ExecuteCommand($"changelevel {map}"));
        return null;
    }

    /// <summary>The panel controls the running session, or else the only person on the server.</summary>
    private int? PanelPlayer() =>
        _session?.Slot ?? (_standIn >= 0 ? _standIn : Utilities.GetPlayers().FirstOrDefault(p => p is { IsValid: true, IsBot: false, IsHLTV: false })?.Slot);

    private void Report(Session session, RepResult rep, RatingChange? rating, bool again)
    {
        var origin = session.Origin(rep.ArenaId);
        _link?.Send(new(Rep: new(session.Mode.Id, origin.Set, origin.Id, rep.Outcome == RepOutcome.Success,
            Math.Round(rep.Duration.TotalSeconds, 2), rep.Kills, rep.Bots, rating, again)));
    }

    private void SendState()
    {
        var team = PanelPlayer() is { } slot ? Utilities.GetPlayerFromSlot(slot)?.Team : null;
        var state = new GameState(Server.MapName,
            team switch { null => PlayerState.None, CsTeam.Terrorist or CsTeam.CounterTerrorist => PlayerState.Ready, _ => PlayerState.NoTeam },
            ModeRegistry.Shared.Modes.OrderBy(m => m.DisplayName, StringComparer.Ordinal).Select(m => new ModeInfo(m.Id, m.DisplayName, m.Description,
                Settings.All.Where(s => m.Uses(s.Name)).ToDictionary(s => s.Name, s => s.Read(m.Defaults)))).ToList(),
            _session?.Info);
        var text = System.Text.Json.JsonSerializer.Serialize(state, Link.Json);
        if (text == _stateSent) return;
        _stateSent = text;
        _link!.Send(new(State: state));
    }
}
