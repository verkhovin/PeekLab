using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Extensions;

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
        RegisterListener<Listeners.OnCustomHudClicked>(OnClicked);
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
        if (_hud is not { IsValid: true })
        {
            _hud = Utilities.CreateEntityByName<CCSCustomHudLayout>("custom_hud_layout");
            if (_hud is not { IsValid: true }) { cmd.ReplyToCommand("Could not create custom_hud_layout."); return; }
            _hud.StrLayout = Layout;
            _hud.DispatchSpawn();
        }
        Show(player, !_open.Contains(player.Slot));
        cmd.ReplyToCommand($"Panel {(_open.Contains(player.Slot) ? "open" : "closed")}. Nothing on screen means the addon is missing.");
    }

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

    private void OnClicked(CCSPlayerController player, CCSCustomHudLayout layout, string buttonId)
    {
        if (_hud is not { IsValid: true } || layout.Index != _hud.Index) return;
        Server.PrintToConsole($"[spike] slot {player.Slot} clicked {buttonId}");
        if (buttonId == "spike_close") { Show(player, false); return; }
        _clicks[player.Slot] = _clicks.GetValueOrDefault(player.Slot) + 1;
        Draw(player);
    }
}
