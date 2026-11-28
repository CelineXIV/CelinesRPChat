using System;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Plugin;

namespace KitC4T.Windows.Pages;

internal sealed class OrchestrionPage
{
    private readonly Plugin plugin;
    private readonly IDalamudPluginInterface pluginInterface;

    public OrchestrionPage(Plugin plugin, IDalamudPluginInterface pluginInterface)
    {
        this.plugin = plugin;
        this.pluginInterface = pluginInterface;
    }

    public void Draw()
    {
        var config = plugin.Configuration;
        UiKit.PageHeader(FontAwesomeIcon.Music, Loc.T("Nav.Orchestrion"), Loc.T("Orchestrion.Description"));

        if (!OrchestrionLoaded())
        {
            UiKit.Callout(FontAwesomeIcon.ExclamationTriangle, UiKit.Warn, Loc.T("Orchestrion.RequiresPorch"));
        }

        var muted = config.MuteOrchestrion;
        if (UiKit.Toggle(Loc.T("Orchestrion.MuteCheckbox") + "##porchMute", ref muted))
        {
            config.MuteOrchestrion = muted;
            plugin.SaveConfiguration();
            plugin.SetOrchestrionMute(muted);
        }

        UiKit.Section(Loc.T("Orchestrion.TimingHeader"));
        ImGui.SetNextItemWidth(UiKit.FieldWidth(240f));
        var delay = config.OrchestrionDelayMs;
        if (ImGui.SliderInt(Loc.T("Orchestrion.Delay"), ref delay, 0, 15000, "%d ms"))
        {
            config.OrchestrionDelayMs = delay;
            plugin.SaveConfiguration();
        }

        UiKit.HelpMarker(Loc.T("Orchestrion.DelayTooltip"));
    }

    private bool orchestrionLoaded;
    private long orchestrionCheckedAt;

    private bool OrchestrionLoaded()
    {
        if (Environment.TickCount64 - orchestrionCheckedAt < 5000 && orchestrionCheckedAt != 0)
        {
            return orchestrionLoaded;
        }

        orchestrionCheckedAt = Environment.TickCount64;
        orchestrionLoaded = Scan();
        return orchestrionLoaded;
    }

    private bool Scan()
    {
        foreach (var installed in pluginInterface.InstalledPlugins)
        {
            if (installed.IsLoaded && installed.InternalName.Contains("Orchestrion", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
