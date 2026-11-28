using Dalamud.Interface;

namespace KitC4T.Windows.Pages;

internal sealed class ControlPage
{
    private readonly Plugin plugin;

    public ControlPage(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Draw()
    {
        var c = plugin.Configuration;
        UiKit.PageHeader(FontAwesomeIcon.Gamepad, Loc.T("Nav.Control"), Loc.T("Control.Description"));

        var enabled = c.LegacyTurnEnabled;
        if (UiKit.Toggle(Loc.T("Control.LegacyTurn") + "##legacyTurn", ref enabled, Loc.T("Control.LegacyTurnTooltip")))
        {
            c.LegacyTurnEnabled = enabled;
            plugin.SaveConfiguration();
        }

        if (enabled && !plugin.Camera.LegacyModeActive)
        {
            UiKit.Callout(FontAwesomeIcon.InfoCircle, UiKit.Warn, Loc.T("Control.NotLegacy"));
        }
    }
}
