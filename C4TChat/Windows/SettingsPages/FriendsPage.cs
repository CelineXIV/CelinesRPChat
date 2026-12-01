using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace C4TChat.Windows.SettingsPages;

internal sealed class FriendsPage
{
    private readonly Plugin plugin;

    public FriendsPage(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Draw()
    {
        var config = plugin.Configuration;
        var scale = ImGuiHelpers.GlobalScale;

        ImGui.TextUnformatted(Loc.T("Friends.SectionNotify"));
        var modeLabels = new[] { Loc.T("Friends.NotifyOff"), Loc.T("Friends.NotifyFavorites"), Loc.T("Friends.NotifyAll") };

        ImGui.SetNextItemWidth(160f * scale);
        var notifyIndex = (int)config.FriendOnlineNotify;
        if (ImGui.Combo(Loc.T("Friends.NotifyLabel"), ref notifyIndex, modeLabels, modeLabels.Length))
        {
            config.FriendOnlineNotify = (FriendNotifyMode)notifyIndex;
            plugin.SaveConfiguration();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(Loc.T("Friends.NotifyTooltip"));
        }

        ImGui.SetNextItemWidth(160f * scale);
        var popupIndex = (int)config.FriendOnlinePopup;
        if (ImGui.Combo(Loc.T("Friends.PopupLabel"), ref popupIndex, modeLabels, modeLabels.Length))
        {
            config.FriendOnlinePopup = (FriendNotifyMode)popupIndex;
            plugin.SaveConfiguration();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(Loc.T("Friends.PopupTooltip"));
        }

        ImGui.SameLine();
        if (ImGui.SmallButton(Loc.T("Friends.PopupTest")))
        {
            plugin.TestFriendPopup();
        }

        if (config.FriendOnlinePopup != FriendNotifyMode.Off)
        {
            ImGui.SetNextItemWidth(160f * scale);
            var seconds = config.FriendPopupSeconds;
            if (ImGui.SliderInt(Loc.T("Friends.PopupDuration") + "##friendPopupSeconds", ref seconds, 2, 30, Loc.T("Friends.PopupSeconds")))
            {
                config.FriendPopupSeconds = seconds;
                plugin.SaveConfiguration();
            }
        }

        var backgroundRefresh = config.FriendBackgroundRefresh;
        if (ImGui.Checkbox(Loc.T("Friends.BackgroundRefresh"), ref backgroundRefresh))
        {
            config.FriendBackgroundRefresh = backgroundRefresh;
            plugin.SaveConfiguration();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(Loc.T("Friends.BackgroundRefreshTooltip"));
        }

        ImGui.Separator();
        ImGui.TextUnformatted(Loc.T("Friends.SectionList"));

        var replaceSocial = config.ReplaceSocialWindow;
        if (ImGui.Checkbox(Loc.T("Settings.ReplaceSocialWindow"), ref replaceSocial))
        {
            config.ReplaceSocialWindow = replaceSocial;
            plugin.SaveConfiguration();
        }

        using (ImRaii.PushColor(ImGuiCol.Text, ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]))
        {
            ImGui.TextWrapped(Loc.T("Settings.ReplaceSocialWindowHint"));
        }

        var lastOnline = config.ShowFriendLastOnline;
        if (ImGui.Checkbox(Loc.T("Friends.ShowLastOnline"), ref lastOnline))
        {
            config.ShowFriendLastOnline = lastOnline;
            plugin.SaveConfiguration();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(Loc.T("Friends.ShowLastOnlineTooltip"));
        }

        var pin = config.SocialPinFavorites;
        if (ImGui.Checkbox(Loc.T("Social.PinFavorites"), ref pin))
        {
            config.SocialPinFavorites = pin;
            plugin.SaveConfiguration();
        }

        var zone = config.SocialHighlightZone;
        if (ImGui.Checkbox(Loc.T("Social.HighlightZone"), ref zone))
        {
            config.SocialHighlightZone = zone;
            plugin.SaveConfiguration();
        }

        var grey = config.SocialGreyOffline;
        if (ImGui.Checkbox(Loc.T("Social.GreyOffline"), ref grey))
        {
            config.SocialGreyOffline = grey;
            plugin.SaveConfiguration();
        }

        using (ImRaii.PushColor(ImGuiCol.Text, ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]))
        {
            ImGui.TextWrapped(Loc.T("Friends.GroupNamesHint"));
        }

        ImGui.Separator();
        ImGui.TextUnformatted(Loc.T("Friends.SectionChat"));

        var estateTeleportEnabled = config.EstateTeleportContextMenuEnabled;
        if (ImGui.Checkbox(Loc.T("Settings.EstateTeleportContextMenu"), ref estateTeleportEnabled))
        {
            config.EstateTeleportContextMenuEnabled = estateTeleportEnabled;
            plugin.SaveConfiguration();
        }

        using (ImRaii.PushColor(ImGuiCol.Text, ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]))
        {
            ImGui.TextWrapped(Loc.T("Settings.EstateTeleportContextMenuHint"));
        }
    }
}
