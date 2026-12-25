using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Capabilities;
using PeekLab.Api;

namespace PeekLab.Modes.Hold;

public sealed class HoldPlugin : BasePlugin
{
    public override string ModuleName => "PeekLab mode: Hold";
    public override string ModuleVersion => "0.1.0";

    private static readonly PluginCapability<ModeRegistry> Registry = new(PeekLabApi.Capability);
    private readonly HoldMode _mode = new();
    private ModeRegistry? _registry;

    public override void OnAllPluginsLoaded(bool hotReload)
    {
        // Get() throws KeyNotFoundException when the core is not installed.
        _registry = Registry.Get();
        _registry?.Register(_mode);
    }

    public override void Unload(bool hotReload) => _registry?.Unregister(_mode);
}
