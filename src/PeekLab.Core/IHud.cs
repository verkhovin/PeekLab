using CounterStrikeSharp.API;

namespace PeekLab.Core;

/// <summary>Every message to the player in the game.</summary>
internal interface IHud
{
    /// <summary>A line that stays readable, for answers and errors.</summary>
    void Tell(int slot, string text);
    /// <summary>A large short message that disappears by itself.</summary>
    void Flash(int slot, string text);
}

internal sealed class ChatHud : IHud
{
    public void Tell(int slot, string text)
    {
        if (Utilities.GetPlayerFromSlot(slot) is { IsValid: true, IsBot: false } player) player.PrintToChat($" \x04[PeekLab]\x01 {text}");
    }

    public void Flash(int slot, string text)
    {
        if (Utilities.GetPlayerFromSlot(slot) is { IsValid: true, IsBot: false } player) player.PrintToCenter(text);
    }
}
