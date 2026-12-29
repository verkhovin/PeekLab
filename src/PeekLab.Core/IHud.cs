namespace PeekLab.Core;

/// <summary>Every message to the player in the game.</summary>
internal interface IHud
{
    /// <summary>A line that stays readable, for answers and errors.</summary>
    void Tell(int slot, string text);
    /// <summary>A large short message that disappears by itself.</summary>
    void Flash(int slot, string text);
    /// <summary>Shows the panel at the side, or changes it. False when this player has none, and then the text belongs in <see cref="Flash"/>.</summary>
    bool Show(int slot, HudView view);
    void Hide();
    /// <summary>For the end of a map, which removes the panel by itself.</summary>
    void Forget();
}

/// <param name="Stats">At most 3.</param>
/// <param name="Result">Null while a rep runs.</param>
internal sealed record HudView(string Mode, string Rep, string Title, IReadOnlyList<HudStat> Stats, HudResult? Result);
/// <param name="Good">Colours the label. Null for no colour.</param>
internal sealed record HudStat(string Value, string Label, bool? Good = null);
internal sealed record HudResult(bool Won, string Title, string Details);
