using System;
using System.Collections.Generic;
using Dalamud.Interface;

namespace KitC4T.Windows;

internal static class QuickShortcuts
{
    public sealed record Shortcut(string Key, FontAwesomeIcon Icon, string Command, Action<Plugin> Run);

    public static readonly IReadOnlyList<Shortcut> All = new List<Shortcut>
    {
        new("GlamourerManager", FontAwesomeIcon.Tshirt, "/ctglamourer", p => p.ToggleGlamourerPreviewWindow()),
        new("KitC4T", FontAwesomeIcon.Toolbox, "/kitc4t", p => p.ToggleMainUi()),
        new("HousingTracker", FontAwesomeIcon.Building, string.Empty, p => p.OpenMainPage(ToolkitPage.HousingTracker)),
        new("ShoppingList", FontAwesomeIcon.ShoppingCart, string.Empty, p => p.OpenMainPage(ToolkitPage.ShoppingList)),
        new("Freecam", FontAwesomeIcon.Video, "/freecam", p => p.Camera.ToggleFreecam()),
        new("TargetRadar", FontAwesomeIcon.Crosshairs, string.Empty, p => p.OpenMainPage(ToolkitPage.TargetRadar)),
        new("NowPlaying", FontAwesomeIcon.Headphones, string.Empty, p => p.SetNowPlayingEnabled(!p.Configuration.NowPlayingEnabled)),
    };

    public static string Label(Shortcut shortcut) => Loc.T("Shortcut." + shortcut.Key);
}
