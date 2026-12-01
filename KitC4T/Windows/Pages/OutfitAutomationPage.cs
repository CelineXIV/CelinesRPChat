using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using KitC4T.Services;

namespace KitC4T.Windows.Pages;

internal sealed class OutfitAutomationPage
{
    private readonly Plugin plugin;
    private Dictionary<Guid, (string DisplayName, string FullPath, uint DisplayColor, bool ShownInQdb)> designs = new();
    private long designsAt;
    private List<(uint Id, string Abbreviation, string Name, int Kind)>? jobs;
    private string designSearch = string.Empty;
    private string? status;
    private bool openAutomationConfirm;

    public OutfitAutomationPage(Plugin plugin)
    {
        this.plugin = plugin;
    }

    private static float S => ImGuiHelpers.GlobalScale;

    public void Draw()
    {
        var config = plugin.Configuration;
        var service = plugin.OutfitAutomation;
        UiKit.Hint(Loc.T("Automation.Description"));

        var enabled = config.OutfitAutomationEnabled;
        if (UiKit.Toggle(Loc.T("Automation.Enable") + "##autoEnable", ref enabled))
        {
            config.OutfitAutomationEnabled = enabled;
            plugin.SaveConfiguration();
        }

        DrawGlamourerAutomation();

        if (Environment.TickCount64 - designsAt > 5000)
        {
            designsAt = Environment.TickCount64;
            designs = plugin.GlamourerIpc.GetDesignList() ?? designs;
        }

        jobs ??= service.Jobs();

        using var disabled = ImRaii.Disabled(!enabled);
        UiKit.Section(Loc.T("Automation.RulesHeader"));
        UiKit.Hint(Loc.T("Automation.RulesHint"));
        if (service.LastAction.Length > 0)
        {
            ImGui.TextColored(UiKit.Good, Loc.T("Automation.Last", service.LastAction));
        }

        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Plus, Loc.T("Automation.AddRule")))
        {
            var me = service.CurrentCharacter();
            config.OutfitRules.Add(new OutfitRule
            {
                Name = Loc.T("Automation.NewRule", config.OutfitRules.Count + 1),
                CharacterName = me?.Name ?? string.Empty,
                CharacterWorld = me?.World ?? 0,
            });
            plugin.SaveConfiguration();
        }

        ImGui.SameLine();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.FileImport, Loc.T("Automation.Import")))
        {
            try
            {
                var count = service.ImportFromGlamourer();
                status = Loc.T("Automation.Imported", count);
            }
            catch (Exception ex)
            {
                status = ex.Message;
            }
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(Loc.T("Automation.ImportTooltip"));
        }

        if (status != null)
        {
            ImGui.TextColored(UiKit.Accent, status);
        }

        ImGui.Spacing();
        OutfitRule? remove = null;
        var move = (Index: -1, Delta: 0);
        for (var i = 0; i < config.OutfitRules.Count; i++)
        {
            var rule = config.OutfitRules[i];
            using var id = ImRaii.PushId(rule.Id.ToString());
            var action = DrawRule(rule, i, config.OutfitRules.Count);
            if (action == -100)
            {
                remove = rule;
            }
            else if (action != 0)
            {
                move = (i, action);
            }

            ImGui.Spacing();
        }

        if (remove != null)
        {
            config.OutfitRules.Remove(remove);
            plugin.SaveConfiguration();
        }
        else if (move.Index >= 0)
        {
            var target = move.Index + move.Delta;
            if (target >= 0 && target < config.OutfitRules.Count)
            {
                (config.OutfitRules[move.Index], config.OutfitRules[target]) = (config.OutfitRules[target], config.OutfitRules[move.Index]);
                plugin.SaveConfiguration();
            }
        }

        if (config.OutfitRules.Count == 0)
        {
            UiKit.EmptyState(FontAwesomeIcon.Magic, Loc.T("Automation.EmptyTitle"), Loc.T("Automation.EmptyText"), null, null);
        }
    }

    private void DrawGlamourerAutomation()
    {
        var glamourer = plugin.GlamourerConfig.AutomationEnabled;
        if (glamourer == true)
        {
            UiKit.Callout(FontAwesomeIcon.ExclamationTriangle, UiKit.Warn, Loc.T("Automation.GlamourerActive"));
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.PowerOff, Loc.T("Automation.GlamourerDisable")))
            {
                openAutomationConfirm = true;
            }
        }
        else if (glamourer == false)
        {
            UiKit.Hint(Loc.T("Automation.GlamourerOff"));
            if (ImGui.SmallButton(Loc.T("Automation.GlamourerEnable")))
            {
                status = plugin.GlamourerConfig.SetAutomationEnabled(true) ?? Loc.T("Automation.GlamourerChanged");
            }
        }

        if (openAutomationConfirm)
        {
            openAutomationConfirm = false;
            ImGui.OpenPopup("##glamAutoConfirm");
        }

        ImGui.SetNextWindowSize(new Vector2(420f * S, 0f));
        using var popup = ImRaii.Popup("##glamAutoConfirm");
        if (!popup)
        {
            return;
        }

        ImGui.TextColored(UiKit.Warn, Loc.T("GlamourerMods.ConfirmTitle"));
        ImGui.Separator();
        ImGui.TextWrapped(Loc.T("Automation.GlamourerConfirm"));
        ImGui.Spacing();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Check, Loc.T("GlamourerMods.ConfirmYes")))
        {
            status = plugin.GlamourerConfig.SetAutomationEnabled(false) ?? Loc.T("Automation.GlamourerChanged");
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Times, Loc.T("GlamourerMods.ConfirmNo")))
        {
            ImGui.CloseCurrentPopup();
        }
    }

    private int DrawRule(OutfitRule rule, int index, int count)
    {
        var result = 0;
        var service = plugin.OutfitAutomation;
        var drawList = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        drawList.ChannelsSplit(2);
        drawList.ChannelsSetCurrent(1);
        ImGui.Indent(10f * S);
        ImGui.Dummy(new Vector2(0f, 4f * S));

        var on = rule.Enabled;
        if (ImGui.Checkbox("##ruleOn", ref on))
        {
            rule.Enabled = on;
            plugin.SaveConfiguration();
        }

        ImGui.SameLine();
        ImGui.SetNextItemWidth(MathF.Min(260f * S, width * 0.4f));
        var name = rule.Name;
        if (ImGui.InputText("##ruleName", ref name, 60))
        {
            rule.Name = name;
            plugin.SaveConfiguration();
        }

        var buttons = ImGui.GetFrameHeight() * 4f + ImGui.GetStyle().ItemSpacing.X * 4f + 10f * S;
        ImGui.SameLine(width - buttons);
        using (ImRaii.Disabled(index == 0))
        {
            if (ImGuiComponents.IconButton(FontAwesomeIcon.ArrowUp))
            {
                result = -1;
            }
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(index == count - 1))
        {
            if (ImGuiComponents.IconButton(FontAwesomeIcon.ArrowDown))
            {
                result = 1;
            }
        }

        ImGui.SameLine();
        if (ImGuiComponents.IconButton(FontAwesomeIcon.Play))
        {
            service.Run(OutfitTrigger.Manual, rule);
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(Loc.T("Automation.TestTooltip"));
        }

        ImGui.SameLine();
        if (ImGuiComponents.IconButton(FontAwesomeIcon.TrashAlt))
        {
            result = -100;
        }

        Label(FontAwesomeIcon.User, Loc.T("Automation.Character"));
        DrawCharacterCombo(rule);

        Label(FontAwesomeIcon.Bolt, Loc.T("Automation.When"));
        var changed = Chip(Loc.T("Automation.Trigger.Login"), ref rule.OnLoginField);
        ImGui.SameLine();
        changed |= Chip(Loc.T("Automation.Trigger.JobChange"), ref rule.OnJobChangeField);
        ImGui.SameLine();
        changed |= Chip(Loc.T("Automation.Trigger.ZoneChange"), ref rule.OnZoneChangeField);
        if (changed)
        {
            plugin.SaveConfiguration();
        }

        Label(FontAwesomeIcon.Briefcase, Loc.T("Automation.Jobs"));
        DrawJobPicker(rule);

        Label(FontAwesomeIcon.Tshirt, Loc.T("Automation.Designs"));
        DrawDesigns(rule);

        ImGui.Dummy(new Vector2(0f, 4f * S));
        ImGui.Unindent(10f * S);
        var end = new Vector2(start.X + width, ImGui.GetCursorScreenPos().Y);
        drawList.ChannelsSetCurrent(0);
        var active = rule.Enabled && plugin.Configuration.OutfitAutomationEnabled;
        drawList.AddRectFilled(start, end, ImGui.GetColorU32(UiKit.Accent with { W = active ? 0.07f : 0.03f }), 10f * S);
        drawList.AddRect(start, end, ImGui.GetColorU32(UiKit.Accent with { W = active ? 0.45f : 0.15f }), 10f * S);
        drawList.ChannelsMerge();
        return result;
    }

    private static void Label(FontAwesomeIcon icon, string text)
    {
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(UiKit.Accent, icon.ToIconString());
        }

        ImGui.SameLine(34f * S);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(text);
        ImGui.SameLine(150f * S);
    }

    private static bool Chip(string label, ref bool value)
    {
        var size = new Vector2(ImGui.CalcTextSize(label).X + 34f * S, ImGui.GetFrameHeight());
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton("##chip" + label, size);
        if (clicked)
        {
            value = !value;
        }

        var hovered = ImGui.IsItemHovered();
        var drawList = ImGui.GetWindowDrawList();
        var anim = Motion.Towards("autochip" + label + pos.Y, value, 14f);
        drawList.AddRectFilled(pos, pos + size, ImGui.GetColorU32(UiKit.Accent with { W = 0.08f + 0.35f * anim + (hovered ? 0.08f : 0f) }), size.Y / 2f);
        drawList.AddRect(pos, pos + size, ImGui.GetColorU32(UiKit.Accent with { W = 0.3f + 0.6f * anim }), size.Y / 2f);
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var glyph = (value ? FontAwesomeIcon.Check : FontAwesomeIcon.Times).ToIconString();
            var glyphSize = ImGui.CalcTextSize(glyph) * 0.8f;
            drawList.AddText(UiBuilder.IconFont, ImGui.GetFontSize() * 0.8f, pos + new Vector2(10f * S, (size.Y - glyphSize.Y) / 2f), ImGui.GetColorU32(value ? UiKit.Accent : UiKit.Muted), glyph);
        }

        drawList.AddText(pos + new Vector2(26f * S, (size.Y - ImGui.GetTextLineHeight()) / 2f), ImGui.GetColorU32(value ? ImGuiCol.Text : ImGuiCol.TextDisabled), label);
        return clicked;
    }

    private void DrawCharacterCombo(OutfitRule rule)
    {
        var service = plugin.OutfitAutomation;
        string Display(string name, uint world) => name.Length == 0 ? Loc.T("Automation.AllCharacters") : world == 0 ? name : name + " @ " + service.WorldName(world);
        ImGui.SetNextItemWidth(MathF.Min(280f * S, ImGui.GetContentRegionAvail().X));
        using var combo = ImRaii.Combo("##ruleChar", Display(rule.CharacterName, rule.CharacterWorld));
        if (!combo)
        {
            return;
        }

        var options = new List<(string Name, uint World)> { (string.Empty, 0) };
        if (service.CurrentCharacter() is { } me)
        {
            options.Add(me);
        }

        foreach (var other in plugin.Configuration.OutfitRules)
        {
            options.Add((other.CharacterName, other.CharacterWorld));
        }

        foreach (var (name, world) in options.Distinct())
        {
            if (ImGui.Selectable(Display(name, world) + "##" + name + world, name == rule.CharacterName && world == rule.CharacterWorld))
            {
                rule.CharacterName = name;
                rule.CharacterWorld = world;
                plugin.SaveConfiguration();
            }
        }
    }

    private void DrawJobPicker(OutfitRule rule)
    {
        var list = jobs ?? new List<(uint, string, string, int)>();
        var preview = rule.Jobs.Count == 0
            ? Loc.T("Automation.AllJobs")
            : string.Join(", ", list.Where(j => rule.Jobs.Contains(j.Id)).Select(j => j.Abbreviation));
        ImGui.SetNextItemWidth(MathF.Min(280f * S, ImGui.GetContentRegionAvail().X));
        using var combo = ImRaii.Combo("##ruleJobs", preview, ImGuiComboFlags.HeightLarge);
        if (!combo)
        {
            return;
        }

        if (ImGui.Selectable(Loc.T("Automation.AllJobs"), rule.Jobs.Count == 0, ImGuiSelectableFlags.DontClosePopups))
        {
            rule.Jobs.Clear();
            plugin.SaveConfiguration();
        }

        var lastKind = -1;
        foreach (var job in list)
        {
            if (job.Kind != lastKind)
            {
                lastKind = job.Kind;
                ImGui.Separator();
                ImGui.TextDisabled(Loc.T("Automation.JobKind" + job.Kind));
            }

            var has = rule.Jobs.Contains(job.Id);
            if (ImGui.Checkbox(job.Abbreviation + "  " + job.Name + "##job" + job.Id, ref has))
            {
                if (has)
                {
                    rule.Jobs.Add(job.Id);
                }
                else
                {
                    rule.Jobs.Remove(job.Id);
                }

                plugin.SaveConfiguration();
            }
        }
    }

    private void DrawDesigns(OutfitRule rule)
    {
        var startX = ImGui.GetCursorPosX();
        var first = true;
        var moveFrom = -1;
        var moveTo = -1;
        var remove = -1;
        for (var i = 0; i < rule.Designs.Count; i++)
        {
            var guid = rule.Designs[i];
            using var id = ImRaii.PushId("d" + i);
            if (!first)
            {
                ImGui.SetCursorPosX(startX);
            }

            first = false;
            var known = designs.TryGetValue(guid, out var info);
            ImGui.AlignTextToFramePadding();
            ImGui.TextDisabled((i + 1) + ".");
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            if (known)
            {
                ImGui.TextUnformatted(info.DisplayName);
                if (ImGui.IsItemHovered())
                {
                    ImGui.SetTooltip(info.FullPath);
                }
            }
            else
            {
                ImGui.TextColored(UiKit.Bad, Loc.T("Automation.DesignMissing"));
            }

            ImGui.SameLine();
            using (ImRaii.Disabled(i == 0))
            {
                if (ImGuiComponents.IconButton(FontAwesomeIcon.ChevronUp))
                {
                    moveFrom = i;
                    moveTo = i - 1;
                }
            }

            ImGui.SameLine();
            using (ImRaii.Disabled(i == rule.Designs.Count - 1))
            {
                if (ImGuiComponents.IconButton(FontAwesomeIcon.ChevronDown))
                {
                    moveFrom = i;
                    moveTo = i + 1;
                }
            }

            ImGui.SameLine();
            if (ImGuiComponents.IconButton(FontAwesomeIcon.Times))
            {
                remove = i;
            }
        }

        if (!first)
        {
            ImGui.SetCursorPosX(startX);
        }

        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Plus, Loc.T("Automation.AddDesign")))
        {
            designSearch = string.Empty;
            ImGui.OpenPopup("##addDesign");
        }

        ImGui.SetNextWindowSize(new Vector2(340f * S, 380f * S));
        using (var popup = ImRaii.Popup("##addDesign"))
        {
            if (popup)
            {
                if (ImGui.IsWindowAppearing())
                {
                    ImGui.SetKeyboardFocusHere();
                }

                ImGui.SetNextItemWidth(-1);
                ImGui.InputTextWithHint("##designSearch", Loc.T("Wardrobe.Search"), ref designSearch, 80);
                using var child = ImRaii.Child("##designList", new Vector2(-1, -1));
                foreach (var (guid, info) in designs.OrderBy(d => d.Value.FullPath, StringComparer.OrdinalIgnoreCase))
                {
                    if (designSearch.Length > 0 && !info.FullPath.Contains(designSearch, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (ImGui.Selectable(info.DisplayName + "##" + guid))
                    {
                        rule.Designs.Add(guid);
                        plugin.SaveConfiguration();
                        ImGui.CloseCurrentPopup();
                    }

                    if (ImGui.IsItemHovered())
                    {
                        ImGui.SetTooltip(info.FullPath);
                    }
                }
            }
        }

        if (remove >= 0)
        {
            rule.Designs.RemoveAt(remove);
            plugin.SaveConfiguration();
        }
        else if (moveFrom >= 0)
        {
            (rule.Designs[moveFrom], rule.Designs[moveTo]) = (rule.Designs[moveTo], rule.Designs[moveFrom]);
            plugin.SaveConfiguration();
        }
    }
}
