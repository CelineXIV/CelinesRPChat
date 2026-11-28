using System;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;

namespace KitC4T.Services;

internal sealed class LifestreamIpc
{
    private readonly IDalamudPluginInterface pluginInterface;
    private readonly IPluginLog log;
    private readonly ICallGateSubscriber<string, string, string, string, bool, bool, (string, int, int, int, int, int, int, bool, bool, string)> buildEntry;
    private readonly ICallGateSubscriber<(string, int, int, int, int, int, int, bool, bool, string), object> goTo;
    private readonly ICallGateSubscriber<bool> isBusy;
    private bool available;
    private long checkedAt;

    public LifestreamIpc(IDalamudPluginInterface pluginInterface, IPluginLog log)
    {
        this.pluginInterface = pluginInterface;
        this.log = log;
        buildEntry = pluginInterface.GetIpcSubscriber<string, string, string, string, bool, bool, (string, int, int, int, int, int, int, bool, bool, string)>("Lifestream.BuildAddressBookEntry");
        goTo = pluginInterface.GetIpcSubscriber<(string, int, int, int, int, int, int, bool, bool, string), object>("Lifestream.GoToHousingAddress");
        isBusy = pluginInterface.GetIpcSubscriber<bool>("Lifestream.IsBusy");
    }

    public bool Available
    {
        get
        {
            var now = Environment.TickCount64;
            if (checkedAt == 0 || now - checkedAt > 5000)
            {
                checkedAt = now;
                available = false;
                foreach (var plugin in pluginInterface.InstalledPlugins)
                {
                    if (plugin.IsLoaded && string.Equals(plugin.InternalName, "Lifestream", StringComparison.OrdinalIgnoreCase))
                    {
                        available = true;
                        break;
                    }
                }
            }

            return available;
        }
    }

    public bool Busy
    {
        get
        {
            try
            {
                return Available && isBusy.InvokeFunc();
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    public bool GoToPlot(string world, string district, int ward, int plot)
    {
        if (!Available)
        {
            return false;
        }

        try
        {
            var entry = buildEntry.InvokeFunc(world, district, ward.ToString(), plot.ToString(), false, false);
            if (entry.Item2 == 0)
            {
                log.Warning($"[KitC4T] Lifestream konnte die Adresse {district} {ward}/{plot} auf {world} nicht auflösen.");
                return false;
            }

            goTo.InvokeAction(entry);
            return true;
        }
        catch (Exception ex)
        {
            log.Warning(ex, "[KitC4T] Lifestream-Reise fehlgeschlagen.");
            return false;
        }
    }
}
