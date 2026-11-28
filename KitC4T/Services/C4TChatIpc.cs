using System;
using Dalamud.Plugin;

namespace KitC4T.Services;

internal sealed class C4TChatIpc
{
    private readonly IDalamudPluginInterface pi;
    private bool available;
    private long checkedAt;

    public C4TChatIpc(IDalamudPluginInterface pi)
    {
        this.pi = pi;
    }

    public bool Available
    {
        get
        {
            var now = Environment.TickCount64;
            if (checkedAt != 0 && now - checkedAt < 5000)
            {
                return available;
            }

            checkedAt = now;
            available = false;
            foreach (var plugin in pi.InstalledPlugins)
            {
                if (plugin.IsLoaded && string.Equals(plugin.InternalName, "C4TChat", StringComparison.OrdinalIgnoreCase))
                {
                    available = true;
                    break;
                }
            }

            return available;
        }
    }

    public bool OpenWhisper(string target)
    {
        try
        {
            pi.GetIpcSubscriber<string, object>("C4TChat.OpenWhisper").InvokeAction(target);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public bool OpenPlayerCard(string name, string world, ulong contentId)
    {
        try
        {
            pi.GetIpcSubscriber<string, string, ulong, object>("C4TChat.OpenPlayerCard").InvokeAction(name, world, contentId);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
