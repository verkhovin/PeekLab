using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Cvars;
using CounterStrikeSharp.API.Modules.Extensions;

namespace PeekLab.Core;

/// <summary>
/// Chat, text in the centre, and the panel at the side. The look of the panel is in the hud folder. Players get it from
/// a Workshop item, which MultiAddonManager sends to them. The server cannot see whether it arrived, so !hud switches to text.
/// </summary>
internal sealed class GameHud : IHud
{
    // The name of the source file. With any other name the game shows nothing and does not say why.
    private const string Layout = "panorama/layout/custom_game/peeklab_hud.xml";
    private const int MostStats = 3;

    private CCSCustomHudLayout? _panel;

    /// <summary>The player wants text and no panel.</summary>
    public bool TextOnly { get; set; }

    /// <summary>For the self-test. Only the server's side: it cannot see what the player sees.</summary>
    public bool IsShown => _panel is { IsValid: true };

    /// <summary>Whether this server sends a panel to its players.</summary>
    public static bool HasPanel => ConVar<string>.Find("mm_client_extra_addons")?.Value is { Length: > 0 };

    public void Tell(int slot, string text)
    {
        if (Utilities.GetPlayerFromSlot(slot) is { IsValid: true, IsBot: false } player) player.PrintToChat($" \x04[PeekLab]\x01 {text}");
    }

    public void Flash(int slot, string text)
    {
        if (Utilities.GetPlayerFromSlot(slot) is { IsValid: true, IsBot: false } player) player.PrintToCenter(text);
    }

    public bool Show(int slot, HudView view)
    {
        if (TextOnly || !HasPanel || Utilities.GetPlayerFromSlot(slot) is not { IsValid: true } player) return false;
        if (_panel is not { IsValid: true })
        {
            _panel = Utilities.CreateEntityByName<CCSCustomHudLayout>("custom_hud_layout");
            if (_panel is not { IsValid: true }) return false;
            _panel.StrLayout = Layout;
            _panel.DispatchSpawn();
        }
        var panel = _panel;
        void Text(string id, string text) => panel.SetDialogVariableStringForPlayer(player, id, "text", text);
        void Class(string id, string name, bool on) => panel.SetHasClassForPlayer(player, id, name, on);

        Text("pl_mode", view.Mode);
        Text("pl_rep", view.Rep);
        Text("pl_title", view.Title);
        for (var i = 0; i < MostStats; i++)
        {
            var stat = view.Stats.ElementAtOrDefault(i);
            Class($"pl_stat_{i}", "on", stat is not null);
            Class($"pl_stat_{i}", "won", stat?.Good == true);
            Class($"pl_stat_{i}", "lost", stat?.Good == false);
            if (stat is null) continue;
            Text($"pl_value_{i}", stat.Value);
            Text($"pl_label_{i}", stat.Label);
        }
        Class("pl_result", "on", view.Result is not null);
        if (view.Result is { } result)
        {
            Class("pl_result", "won", result.Won);
            Text("pl_outcome", result.Title);
            Text("pl_details", result.Details);
        }
        Class("pl", "shown", true);
        return true;
    }

    // What it shows belongs to the slot, and the next player in it would see it too. So it goes away as a whole.
    public void Hide()
    {
        if (_panel is { IsValid: true }) _panel.Remove();
        Forget();
    }

    public void Forget() => _panel = null;
}
