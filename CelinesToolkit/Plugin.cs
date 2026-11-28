using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Text;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace CelinesToolkit;

public sealed class Plugin : IDalamudPlugin
{
    private const string NewInternalName = "KitC4T";

    private readonly IDalamudPluginInterface pluginInterface;
    private readonly IChatGui chatGui;
    private readonly IClientState clientState;
    private readonly WindowSystem windowSystem = new("CelinesToolkit");
    private readonly RenameWindow window;
    private bool notified;

    public Plugin(IDalamudPluginInterface pluginInterface, IChatGui chatGui, IClientState clientState)
    {
        this.pluginInterface = pluginInterface;
        this.chatGui = chatGui;
        this.clientState = clientState;

        window = new RenameWindow(this) { IsOpen = true };
        windowSystem.AddWindow(window);

        pluginInterface.UiBuilder.Draw += windowSystem.Draw;
        pluginInterface.UiBuilder.OpenMainUi += OpenWindow;
        pluginInterface.UiBuilder.OpenConfigUi += OpenWindow;
        clientState.Login += OnLogin;

        if (clientState.IsLoggedIn)
        {
            Notify();
        }
    }

    internal bool German => pluginInterface.UiLanguage.StartsWith("de", StringComparison.OrdinalIgnoreCase);

    internal string T(string de, string en) => German ? de : en;

    internal bool NewPluginLoaded
    {
        get
        {
            foreach (var plugin in pluginInterface.InstalledPlugins)
            {
                if (string.Equals(plugin.InternalName, NewInternalName, StringComparison.OrdinalIgnoreCase) && plugin.IsLoaded)
                {
                    return true;
                }
            }

            return false;
        }
    }

    internal void OpenInstallerForNew() => pluginInterface.OpenPluginInstallerTo(PluginInstallerOpenKind.AllPlugins, NewInternalName);

    internal void OpenInstallerForOld() => pluginInterface.OpenPluginInstallerTo(PluginInstallerOpenKind.InstalledPlugins, "CelinesToolkit");

    private void OpenWindow() => window.IsOpen = true;

    private void OnLogin() => Notify();

    private void Notify()
    {
        if (notified)
        {
            return;
        }

        notified = true;
        var text = NewPluginLoaded
            ? T("CelinesToolkit heißt jetzt KitC4T und läuft bereits - du kannst CelinesToolkit deinstallieren.", "CelinesToolkit is now KitC4T and it is already running - you can uninstall CelinesToolkit.")
            : T("CelinesToolkit heißt jetzt KitC4T! Bitte installiere KitC4T aus dem Plugin-Installer - deine Makros, Einstellungen und Vorschaubilder werden automatisch übernommen.", "CelinesToolkit is now KitC4T! Please install KitC4T from the plugin installer - your macros, settings and preview images are carried over automatically.");
        chatGui.Print(new XivChatEntry { Type = XivChatType.Echo, Message = "[CelinesToolkit] " + text });
    }

    public void Dispose()
    {
        clientState.Login -= OnLogin;
        pluginInterface.UiBuilder.Draw -= windowSystem.Draw;
        pluginInterface.UiBuilder.OpenMainUi -= OpenWindow;
        pluginInterface.UiBuilder.OpenConfigUi -= OpenWindow;
        windowSystem.RemoveAllWindows();
    }

    private sealed class RenameWindow : Window
    {
        private readonly Plugin plugin;

        public RenameWindow(Plugin plugin)
            : base("CelinesToolkit → KitC4T###celinestoolkitRename", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse)
        {
            this.plugin = plugin;
            PositionCondition = ImGuiCond.FirstUseEver;
        }

        public override void Draw()
        {
            var accent = new Vector4(1f, 0.24f, 0.78f, 1f);
            ImGui.TextColored(accent, plugin.T("CelinesToolkit heißt jetzt KitC4T", "CelinesToolkit is now KitC4T"));
            ImGui.Spacing();

            using (Dalamud.Interface.Utility.Raii.ImRaii.TextWrapPos(420f))
            {
                if (plugin.NewPluginLoaded)
                {
                    ImGui.TextUnformatted(plugin.T(
                        "KitC4T ist installiert und hat deine Makros, Einstellungen und Vorschaubilder übernommen. Du kannst CelinesToolkit jetzt deinstallieren.",
                        "KitC4T is installed and has carried over your macros, settings and preview images. You can uninstall CelinesToolkit now."));
                }
                else
                {
                    ImGui.TextUnformatted(plugin.T(
                        "Das Toolkit hat einen neuen Namen und läuft ab sofort als eigenes Plugin. Installiere KitC4T aus dem Plugin-Installer - beim ersten Start übernimmt es automatisch alle Makros, Einstellungen und Vorschaubilder aus CelinesToolkit.",
                        "The toolkit has a new name and now runs as its own plugin. Install KitC4T from the plugin installer - on its first start it carries over all macros, settings and preview images from CelinesToolkit automatically."));
                    ImGui.Spacing();
                    ImGui.TextDisabled(plugin.T(
                        "Danach kannst du CelinesToolkit deinstallieren.",
                        "Afterwards you can uninstall CelinesToolkit."));
                }
            }

            ImGui.Spacing();
            if (plugin.NewPluginLoaded)
            {
                if (ImGui.Button(plugin.T("CelinesToolkit deinstallieren", "Uninstall CelinesToolkit")))
                {
                    plugin.OpenInstallerForOld();
                }
            }
            else
            {
                if (ImGui.Button(plugin.T("KitC4T installieren", "Install KitC4T")))
                {
                    plugin.OpenInstallerForNew();
                }
            }

            ImGui.SameLine();
            if (ImGui.Button(plugin.T("Schließen", "Close")))
            {
                IsOpen = false;
            }
        }
    }
}
