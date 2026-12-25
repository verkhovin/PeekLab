using PeekLab.Api;
using PeekLab.Domain;

namespace PeekLab.Core;

/// <summary>The only way to control bots, so that BotController can be replaced.</summary>
internal interface IBotDriver
{
    /// <summary>Stops the bot's own AI and takes over its view and movement. Needed again after each respawn.</summary>
    bool Attach(int slot, float pitch, float yaw, Stance stance);
    /// <summary>Returns false when control was lost.</summary>
    bool Apply(int slot, in BotOutput output);
    void Release(int slot);
    void ReleaseAll();
    /// <summary>Drops everything without calling the engine, because the map and its bots are already gone.</summary>
    void Forget();
}
