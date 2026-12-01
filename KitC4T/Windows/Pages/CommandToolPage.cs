using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;

namespace KitC4T.Windows.Pages;

internal sealed class CommandToolPage
{
    private readonly Plugin plugin;
    private Guid? selectedId;
    private string search = string.Empty;
    private readonly QuickBarPage quickBarPage;
    private bool selectQuickBar;

    public CommandToolPage(Plugin plugin)
    {
        this.plugin = plugin;
        quickBarPage = new QuickBarPage(plugin);
    }

    public void ShowQuickBar() => selectQuickBar = true;

    public void Draw()
    {
        var config = plugin.Configuration;
        UiKit.PageHeader(FontAwesomeIcon.Bolt, Loc.T("Nav.CommandTool"), Loc.T("Macro.PageDescription"));

        using var tabs = ImRaii.TabBar("##commandTabs");
        if (!tabs)
        {
            return;
        }

        using (var macros = ImRaii.TabItem(Loc.T("Macro.TabCommands")))
        {
            if (macros)
            {
                ImGui.Spacing();
                DrawMacroList(config);
                ImGui.SameLine();
                DrawMacroDetails(config);
            }
        }

        var flags = selectQuickBar ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
        selectQuickBar = false;
        using (var quick = ImRaii.TabItem(Loc.T("Nav.QuickBar"), flags))
        {
            if (quick)
            {
                ImGui.Spacing();
                quickBarPage.Draw();
            }
        }
    }

    private void DrawMacroList(Configuration config)
    {
        var scale = UiKit.Scale;
        var listWidth = 210f * scale;
        using var group = ImRaii.Group();

        ImGui.SetNextItemWidth(listWidth);
        ImGui.InputTextWithHint("##macroSearch", Loc.T("Macro.SearchHint"), ref search, 100);

        var footer = ImGui.GetFrameHeightWithSpacing();
        using (ImRaii.Child("##macroList", new Vector2(listWidth, -footer), true))
        {
            if (config.Macros.Count == 0)
            {
                UiKit.Hint(Loc.T("Macro.Empty"));
            }

            foreach (var macro in config.Macros)
            {
                if (search.Length > 0 && !macro.Name.Contains(search, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                DrawListEntry(macro);
            }
        }

        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Plus, Loc.T("Macro.New")))
        {
            var macro = new MacroSequence { Name = Loc.T("Macro.NewDefaultName", config.Macros.Count + 1) };
            macro.Commands.Add(new MacroCommandEntry());
            config.Macros.Add(macro);
            selectedId = macro.Id;
            plugin.SaveConfiguration();
        }
    }

    private void DrawListEntry(MacroSequence macro)
    {
        var scale = UiKit.Scale;
        var selected = macro.Id == selectedId;
        var running = plugin.RunningMacroId == macro.Id;
        var pos = ImGui.GetCursorScreenPos();
        var height = ImGui.GetFrameHeight();
        if (ImGui.Selectable("##m" + macro.Id, selected, ImGuiSelectableFlags.AllowDoubleClick, new Vector2(0, height)))
        {
            selectedId = macro.Id;
            if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
            {
                plugin.RunMacro(macro);
            }
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(Loc.T("Macro.DoubleClickHint"));
        }

        var drawList = ImGui.GetWindowDrawList();
        var width = ImGui.GetItemRectSize().X;
        if (selected)
        {
            drawList.AddRectFilled(pos, pos + new Vector2(3f * scale, height), ImGui.GetColorU32(UiKit.Accent), 2f * scale);
        }

        var textY = pos.Y + (height - ImGui.GetTextLineHeight()) / 2f;
        drawList.AddText(new Vector2(pos.X + 8f * scale, textY), ImGui.GetColorU32(ImGuiCol.Text), macro.Name);

        var badges = string.Empty;
        if (running)
        {
            badges += FontAwesomeIcon.Play.ToIconString();
        }

        if (macro.RunOnLogin)
        {
            badges += FontAwesomeIcon.SignInAlt.ToIconString();
        }

        if (macro.ShowInQuickBar)
        {
            badges += FontAwesomeIcon.Bolt.ToIconString();
        }

        if (badges.Length > 0)
        {
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                var size = ImGui.CalcTextSize(badges);
                var color = running ? UiKit.Good : UiKit.Muted;
                drawList.AddText(new Vector2(pos.X + width - size.X - 6f * scale, pos.Y + (height - size.Y) / 2f), ImGui.GetColorU32(color), badges);
            }
        }
    }

    private void DrawMacroDetails(Configuration config)
    {
        using var child = ImRaii.Child("##macroDetails", Vector2.Zero, false);
        var index = config.Macros.FindIndex(m => m.Id == selectedId);
        if (index < 0)
        {
            UiKit.Hint(Loc.T("Macro.SelectHint"));
            UiKit.Section(Loc.T("Macro.DefaultsHeader"));
            DrawDefaultDelay(config);
            UiKit.Section(Loc.T("Macro.SyntaxHeader"));
            UiKit.Hint(Loc.T("Macro.SyntaxHint"));
            return;
        }

        var macro = config.Macros[index];
        var running = plugin.RunningMacroId == macro.Id;

        ImGui.SetNextItemWidth(MathF.Max(120f * UiKit.Scale, ImGui.GetContentRegionAvail().X));
        var name = macro.Name;
        if (ImGui.InputTextWithHint("##macroName", Loc.T("Macro.Name"), ref name, 100))
        {
            macro.Name = name;
            plugin.SaveConfiguration();
        }

        if (running)
        {
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Stop, Loc.T("Macro.Stop")))
            {
                plugin.StopMacros();
            }

            ImGui.SameLine();
            ImGui.TextColored(UiKit.Good, Loc.T("Macro.Running", plugin.MacroStepsLeft));
        }
        else if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Play, Loc.T("Macro.Run")))
        {
            plugin.RunMacro(macro);
        }

        ImGui.SameLine();
        if (ImGuiComponents.IconButton(FontAwesomeIcon.Copy))
        {
            var copy = new MacroSequence
            {
                Name = macro.Name + " (2)",
                RunOnLogin = false,
                ShowInQuickBar = macro.ShowInQuickBar,
                DelayOverrideMs = macro.DelayOverrideMs,
                Commands = macro.Commands.Select(c => new MacroCommandEntry { Text = c.Text }).ToList(),
            };
            config.Macros.Insert(index + 1, copy);
            selectedId = copy.Id;
            plugin.SaveConfiguration();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(Loc.T("Macro.Duplicate"));
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(index == 0))
        {
            if (ImGuiComponents.IconButton(FontAwesomeIcon.ArrowUp))
            {
                (config.Macros[index - 1], config.Macros[index]) = (config.Macros[index], config.Macros[index - 1]);
                plugin.SaveConfiguration();
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(Loc.T("Macro.MoveUp"));
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(index >= config.Macros.Count - 1))
        {
            if (ImGuiComponents.IconButton(FontAwesomeIcon.ArrowDown))
            {
                (config.Macros[index + 1], config.Macros[index]) = (config.Macros[index], config.Macros[index + 1]);
                plugin.SaveConfiguration();
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(Loc.T("Macro.MoveDown"));
        }

        ImGui.SameLine();
        if (ImGuiComponents.IconButton(FontAwesomeIcon.Terminal))
        {
            ImGui.SetClipboardText("/ctrun " + macro.Name);
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(Loc.T("Macro.CopyCommand", macro.Name));
        }

        ImGui.SameLine();
        if (UiKit.DangerButton(FontAwesomeIcon.TrashAlt, Loc.T("Macro.Delete")))
        {
            if (ImGui.GetIO().KeyCtrl)
            {
                DeleteMacro(config, index);
                return;
            }

            ImGui.OpenPopup("##deleteMacro");
        }

        if (UiKit.ConfirmPopup("##deleteMacro", Loc.T("Macro.DeleteConfirm", macro.Name), Loc.T("Macro.Delete")))
        {
            DeleteMacro(config, index);
            return;
        }

        UiKit.Section(Loc.T("Macro.OptionsHeader"));
        var runOnLogin = macro.RunOnLogin;
        if (UiKit.Toggle(Loc.T("Macro.RunOnLogin") + "##runOnLogin", ref runOnLogin))
        {
            macro.RunOnLogin = runOnLogin;
            plugin.SaveConfiguration();
        }

        var inQuickBar = macro.ShowInQuickBar;
        if (UiKit.Toggle(Loc.T("Macro.ShowInQuickBar") + "##inQuickBar", ref inQuickBar, Loc.T("Macro.ShowInQuickBarTooltip")))
        {
            macro.ShowInQuickBar = inQuickBar;
            plugin.SaveConfiguration();
        }

        var ownDelay = macro.DelayOverrideMs.HasValue;
        if (UiKit.Toggle(Loc.T("Macro.OwnDelay") + "##ownDelay", ref ownDelay))
        {
            macro.DelayOverrideMs = ownDelay ? config.DelayMs : null;
            plugin.SaveConfiguration();
        }

        if (macro.DelayOverrideMs is { } own)
        {
            ImGui.SameLine();
            ImGui.SetNextItemWidth(130f * UiKit.Scale);
            if (ImGui.DragInt("##ownDelayValue", ref own, 10f, 0, 10000, "%d ms", ImGuiSliderFlags.AlwaysClamp))
            {
                macro.DelayOverrideMs = own;
                plugin.SaveConfiguration();
            }
        }
        else
        {
            ImGui.SameLine();
            ImGui.SetNextItemWidth(130f * UiKit.Scale);
            var shared = config.DelayMs;
            if (ImGui.DragInt("##sharedDelay", ref shared, 10f, 0, 10000, "%d ms", ImGuiSliderFlags.AlwaysClamp))
            {
                config.DelayMs = shared;
                plugin.SaveConfiguration();
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(Loc.T("Delay.Tooltip"));
            }
        }

        UiKit.Section(Loc.T("Macro.CommandsHeader"));
        DrawCommands(macro);
    }

    private void DrawCommands(MacroSequence macro)
    {
        var scale = UiKit.Scale;
        var removeIndex = -1;
        var buttonWidth = ImGui.GetFrameHeight();
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var numberWidth = 22f * scale;

        for (var i = 0; i < macro.Commands.Count; i++)
        {
            using var id = ImRaii.PushId(i);
            ImGui.AlignTextToFramePadding();
            ImGui.TextDisabled((i + 1).ToString().PadLeft(2));
            ImGui.SameLine(numberWidth + spacing);

            var inputWidth = ImGui.GetContentRegionAvail().X - (buttonWidth + spacing) * 3f;
            ImGui.SetNextItemWidth(MathF.Max(80f * scale, inputWidth));
            var text = macro.Commands[i].Text;
            if (ImGui.InputTextWithHint("##cmd", "/emote wave", ref text, 500))
            {
                macro.Commands[i].Text = text;
                plugin.SaveConfiguration();
            }

            ImGui.SameLine();
            using (ImRaii.Disabled(i == 0))
            {
                if (ImGuiComponents.IconButton(FontAwesomeIcon.ChevronUp))
                {
                    (macro.Commands[i - 1], macro.Commands[i]) = (macro.Commands[i], macro.Commands[i - 1]);
                    plugin.SaveConfiguration();
                }
            }

            ImGui.SameLine();
            using (ImRaii.Disabled(i >= macro.Commands.Count - 1))
            {
                if (ImGuiComponents.IconButton(FontAwesomeIcon.ChevronDown))
                {
                    (macro.Commands[i + 1], macro.Commands[i]) = (macro.Commands[i], macro.Commands[i + 1]);
                    plugin.SaveConfiguration();
                }
            }

            ImGui.SameLine();
            if (ImGuiComponents.IconButton(FontAwesomeIcon.Times))
            {
                removeIndex = i;
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(Loc.T("Macro.Remove"));
            }
        }

        if (removeIndex >= 0)
        {
            macro.Commands.RemoveAt(removeIndex);
            plugin.SaveConfiguration();
        }

        ImGui.Spacing();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Plus, Loc.T("Macro.AddCommand")))
        {
            macro.Commands.Add(new MacroCommandEntry());
            plugin.SaveConfiguration();
        }

        ImGui.SameLine();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Hourglass, Loc.T("Macro.AddWait")))
        {
            macro.Commands.Add(new MacroCommandEntry { Text = "/wait 1" });
            plugin.SaveConfiguration();
        }

        ImGui.Spacing();
        UiKit.Hint(Loc.T("Macro.SyntaxHint"));
    }

    private void DrawDefaultDelay(Configuration config)
    {
        ImGui.SetNextItemWidth(160f * UiKit.Scale);
        var delay = config.DelayMs;
        if (ImGui.DragInt(Loc.T("Delay.Label") + "##delay", ref delay, 10f, 0, 10000, "%d ms", ImGuiSliderFlags.AlwaysClamp))
        {
            config.DelayMs = delay;
            plugin.SaveConfiguration();
        }

        UiKit.HelpMarker(Loc.T("Delay.Tooltip"));
    }

    private void DeleteMacro(Configuration config, int index)
    {
        if (plugin.RunningMacroId == config.Macros[index].Id)
        {
            plugin.StopMacros();
        }

        config.Macros.RemoveAt(index);
        selectedId = null;
        plugin.SaveConfiguration();
    }
}
