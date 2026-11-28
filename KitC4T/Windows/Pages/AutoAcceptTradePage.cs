using System;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;

namespace KitC4T.Windows.Pages;

internal sealed class AutoAcceptTradePage
{
    private readonly Plugin plugin;
    private string newWhitelistEntry = string.Empty;

    public AutoAcceptTradePage(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Draw()
    {
        var config = plugin.Configuration;
        UiKit.PageHeader(FontAwesomeIcon.Handshake, Loc.T("Nav.AutoAcceptTrade"), Loc.T("AutoAcceptTrade.Description"));
        UiKit.Callout(FontAwesomeIcon.InfoCircle, UiKit.Warn, Loc.T("AutoAcceptTrade.PhaseOneNote"));

        var enabled = config.AutoAcceptTradeEnabled;
        if (UiKit.Toggle(Loc.T("AutoAcceptTrade.EnableCheckbox") + "##tradeEnable", ref enabled))
        {
            plugin.SetAutoAcceptTradeEnabled(enabled);
        }

        UiKit.Section(Loc.T("AutoAcceptTrade.WhitelistHeader") + $" ({config.AutoAcceptTradeWhitelist.Count})");

        var removeIndex = -1;
        if (config.AutoAcceptTradeWhitelist.Count == 0)
        {
            UiKit.Hint(Loc.T("AutoAcceptTrade.Empty"));
        }

        for (var i = 0; i < config.AutoAcceptTradeWhitelist.Count; i++)
        {
            using var id = ImRaii.PushId(i);
            if (ImGuiComponents.IconButton(FontAwesomeIcon.Times))
            {
                removeIndex = i;
            }

            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            var entry = config.AutoAcceptTradeWhitelist[i];
            var at = entry.IndexOf('@');
            if (at > 0)
            {
                ImGui.TextUnformatted(entry[..at]);
                ImGui.SameLine(0, 2f);
                ImGui.TextDisabled(entry[at..]);
            }
            else
            {
                ImGui.TextUnformatted(entry);
            }
        }

        if (removeIndex >= 0)
        {
            config.AutoAcceptTradeWhitelist.RemoveAt(removeIndex);
            plugin.SaveConfiguration();
        }

        UiKit.Section(Loc.T("AutoAcceptTrade.AddHeader"));
        ImGui.SetNextItemWidth(UiKit.FieldWidth(250f));
        var submitted = ImGui.InputTextWithHint("##autoAcceptTradeNewEntry", Loc.T("AutoAcceptTrade.WhitelistInputHint"), ref newWhitelistEntry, 100, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine();
        var canAdd = IsValid(newWhitelistEntry);
        using (ImRaii.Disabled(!canAdd))
        {
            if ((ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Plus, Loc.T("AutoAcceptTrade.WhitelistAdd")) || submitted) && canAdd)
            {
                Add(newWhitelistEntry);
                newWhitelistEntry = string.Empty;
            }
        }

        var target = plugin.TargetPlayerKey();
        ImGui.SameLine();
        using (ImRaii.Disabled(target == null))
        {
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Crosshairs, Loc.T("AutoAcceptTrade.AddTarget")) && target != null)
            {
                Add(target);
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(target ?? Loc.T("AutoAcceptTrade.NoTarget"));
        }
    }

    private static bool IsValid(string entry)
    {
        var trimmed = entry.Trim();
        var at = trimmed.IndexOf('@');
        return at > 0 && at < trimmed.Length - 1;
    }

    private void Add(string entry)
    {
        var trimmed = entry.Trim();
        if (plugin.Configuration.AutoAcceptTradeWhitelist.Exists(e => string.Equals(e, trimmed, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        plugin.Configuration.AutoAcceptTradeWhitelist.Add(trimmed);
        plugin.SaveConfiguration();
    }
}
