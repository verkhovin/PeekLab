using System.Diagnostics;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Extensions;
using Microsoft.Extensions.Logging;

namespace PeekLab.Spikes;

/// <summary>Milestone 0 throwaway: show one clickable panel and count clicks.</summary>
public sealed class HudSpikePlugin : BasePlugin
{
    public override string ModuleName => "PeekLab HUD spike";
    public override string ModuleVersion => "0.0.1";

    // The source path, with .xml. Other forms render nothing and give no error.
    private const string Layout = "panorama/layout/custom_game/peeklab_spike.xml";

    private CCSCustomHudLayout? _hud;
    private readonly HashSet<int> _open = [];
    private readonly Dictionary<int, int> _clicks = [];

    public override void Load(bool hotReload)
    {
        // Commands and clicks run while the server handles a network message. If that takes too long, CS2
        // disconnects the player with "Overflow error", so the work always waits for the next frame.
        RegisterListener<Listeners.OnCustomHudClicked>((player, layout, button) =>
        {
            var (slot, index) = (player.Slot, layout.Index);
            Server.NextFrame(() => OnClicked(slot, index, button));
        });
        RegisterListener<Listeners.OnMapStart>(_ => AddTimer(3f, Create));
        if (hotReload) Create();
        RegisterListener<Listeners.OnMapEnd>(() => { _hud = null; _open.Clear(); });
        RegisterListener<Listeners.OnClientDisconnect>(slot => { _open.Remove(slot); _clicks.Remove(slot); });
    }

    public override void Unload(bool hotReload)
    {
        foreach (var slot in _open.ToList())
            if (Utilities.GetPlayerFromSlot(slot) is { IsValid: true } p) Show(p, false);
        if (_hud is { IsValid: true }) _hud.Remove();
    }

    [ConsoleCommand("css_sp_hud", "Open or close the test panel")]
    public void OnHud(CCSPlayerController? player, CommandInfo cmd)
    {
        if (player is not { IsValid: true, IsBot: false }) return;
        var slot = player.Slot;
        Server.NextFrame(() =>
        {
            if (Utilities.GetPlayerFromSlot(slot) is not { IsValid: true } p) return;
            Create();
            Show(p, !_open.Contains(slot));
            p.PrintToChat($" [spike] Panel {(_open.Contains(slot) ? "open" : "closed")}. Nothing on screen means the addon is missing.");
        });
    }

    /// <summary>The first use of the HUD API is slow, so do it before anyone needs the panel.</summary>
    private void Create()
    {
        if (_hud is { IsValid: true }) return;
        var watch = Stopwatch.StartNew();
        _hud = Utilities.CreateEntityByName<CCSCustomHudLayout>("custom_hud_layout");
        if (_hud is not { IsValid: true }) { Logger.LogError("[spike] could not create custom_hud_layout"); return; }
        _hud.StrLayout = Layout;
        _hud.DispatchSpawn();
        Logger.LogInformation("[spike] HUD entity created in {Ms} ms", watch.ElapsedMilliseconds);
    }

    [ConsoleCommand("sp_hud_check", "Self-test: time the panel calls on a bot")]
    [CommandHelper(whoCanExecute: CommandUsage.SERVER_ONLY)]
    public void OnCheck(CCSPlayerController? player, CommandInfo cmd) => AddTimer(20f, () =>
    {
        if (Utilities.GetPlayers().FirstOrDefault(p => p.IsBot) is not { } bot) { Logger.LogError("[spike] HUD check: no bot"); return; }
        for (var i = 1; i <= 4; i++)
        {
            var watch = Stopwatch.StartNew();
            Create();
            Show(bot, i % 2 == 1);
            Logger.LogInformation("[spike] HUD check {I}: open {Open}, {Ms} ms", i, _open.Contains(bot.Slot), watch.ElapsedMilliseconds);
        }
    });

    private void Show(CCSPlayerController player, bool on)
    {
        if (_hud is not { IsValid: true }) return;
        if (on) _open.Add(player.Slot); else _open.Remove(player.Slot);
        Draw(player);
        _hud.SetHasClassForPlayer(player, "spike_window", "shown", on);
        _hud.SetInputCaptureEnabled(player, on);
    }

    private void Draw(CCSPlayerController player)
    {
        var n = _clicks.GetValueOrDefault(player.Slot);
        _hud!.SetDialogVariableStringForPlayer(player, "spike_count", "text", $"Clicks received by the server: {n}");
        // Widths cannot be sent, so the bar uses fixed classes.
        for (var i = 0; i <= 4; i++) _hud!.SetHasClassForPlayer(player, "spike_bar", $"w{i}", i == n % 5);
    }

    private void OnClicked(int slot, uint layoutIndex, string buttonId)
    {
        if (_hud is not { IsValid: true } || layoutIndex != _hud.Index) return;
        if (Utilities.GetPlayerFromSlot(slot) is not { IsValid: true } player) return;
        Logger.LogInformation("[spike] slot {Slot} clicked {Button}", player.Slot, buttonId);
        if (buttonId == "spike_close") { Show(player, false); return; }
        _clicks[player.Slot] = _clicks.GetValueOrDefault(player.Slot) + 1;
        Draw(player);
    }
}
