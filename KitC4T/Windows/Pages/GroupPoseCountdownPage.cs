using KitC4T.Services;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;

namespace KitC4T.Windows.Pages;

internal sealed class GroupPoseCountdownPage
{
    private readonly Plugin plugin;
    private string newCodeword = string.Empty;
    private string newCommand = string.Empty;
    private int newDelayMs;

    public GroupPoseCountdownPage(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Draw()
    {
        var config = plugin.Configuration;
        UiKit.PageHeader(FontAwesomeIcon.Users, Loc.T("Nav.GroupPoseCountdown"), Loc.T("GroupPoseCountdown.Description"));
        UiKit.Callout(FontAwesomeIcon.ExclamationTriangle, UiKit.Warn, Loc.T("GroupPoseCountdown.SafetyNote"));

        var enabled = config.GroupPoseCountdownEnabled;
        if (UiKit.Toggle(Loc.T("GroupPoseCountdown.EnableCheckbox") + "##gpEnable", ref enabled))
        {
            plugin.SetGroupPoseCountdownEnabled(enabled);
        }

        ImGui.SetNextItemWidth(UiKit.FieldWidth(200f));
        var cooldown = config.GroupPoseCooldownMs;
        if (ImGui.SliderInt(Loc.T("GroupPoseCountdown.Cooldown"), ref cooldown, 0, 15000, "%d ms"))
        {
            config.GroupPoseCooldownMs = cooldown;
            plugin.SaveConfiguration();
        }

        UiKit.HelpMarker(Loc.T("GroupPoseCountdown.CooldownTooltip"));

        UiKit.Section(Loc.T("GroupPoseCountdown.TriggersHeader"));

        var removeIndex = -1;
        var triggers = config.GroupPoseCountdownTriggers;
        if (triggers.Count == 0)
        {
            UiKit.Hint(Loc.T("GroupPoseCountdown.Empty"));
        }
        else if (ImGui.BeginTable("##groupPoseCountdownTriggers", 6, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp))
        {
            var scale = UiKit.Scale;
            ImGui.TableSetupColumn("##on", ImGuiTableColumnFlags.WidthFixed, ImGui.GetFrameHeight());
            ImGui.TableSetupColumn(Loc.T("GroupPoseCountdown.ColumnCodeword"), ImGuiTableColumnFlags.WidthStretch, 1f);
            ImGui.TableSetupColumn(Loc.T("GroupPoseCountdown.ColumnCommand"), ImGuiTableColumnFlags.WidthStretch, 1.5f);
            ImGui.TableSetupColumn(Loc.T("GroupPoseCountdown.ColumnDelay"), ImGuiTableColumnFlags.WidthFixed, 100f * scale);
            ImGui.TableSetupColumn(Loc.T("GroupPoseCountdown.ColumnWholeWord"), ImGuiTableColumnFlags.WidthFixed, 60f * scale);
            ImGui.TableSetupColumn("##actions", ImGuiTableColumnFlags.WidthFixed, ImGui.GetFrameHeight() * 2f + ImGui.GetStyle().ItemSpacing.X);
            ImGui.TableHeadersRow();

            for (var i = 0; i < triggers.Count; i++)
            {
                var trigger = triggers[i];
                using var id = ImRaii.PushId(i);
                ImGui.TableNextRow();

                ImGui.TableNextColumn();
                var on = trigger.Enabled;
                if (ImGui.Checkbox("##on", ref on))
                {
                    trigger.Enabled = on;
                    plugin.SaveConfiguration();
                }

                ImGui.TableNextColumn();
                ImGui.SetNextItemWidth(-1);
                var codeword = trigger.Codeword;
                if (ImGui.InputText("##codeword", ref codeword, 100))
                {
                    trigger.Codeword = codeword;
                    plugin.SaveConfiguration();
                }

                ImGui.TableNextColumn();
                ImGui.SetNextItemWidth(-1);
                var command = trigger.Command;
                if (ImGui.InputText("##command", ref command, 200))
                {
                    trigger.Command = command;
                    plugin.SaveConfiguration();
                }

                ImGui.TableNextColumn();
                ImGui.SetNextItemWidth(-1);
                var delayMs = trigger.DelayMs;
                if (DrawDelayInput("##delay", ref delayMs))
                {
                    trigger.DelayMs = delayMs;
                    plugin.SaveConfiguration();
                }

                ImGui.TableNextColumn();
                var whole = trigger.WholeWord;
                if (ImGui.Checkbox("##whole", ref whole))
                {
                    trigger.WholeWord = whole;
                    plugin.SaveConfiguration();
                }

                if (ImGui.IsItemHovered())
                {
                    ImGui.SetTooltip(Loc.T("GroupPoseCountdown.WholeWordTooltip"));
                }

                ImGui.TableNextColumn();
                using (ImRaii.Disabled(string.IsNullOrWhiteSpace(trigger.Command)))
                {
                    if (ImGuiComponents.IconButton(FontAwesomeIcon.Play))
                    {
                        plugin.TestGroupPose(trigger);
                    }
                }

                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                {
                    ImGui.SetTooltip(Loc.T("GroupPoseCountdown.Test"));
                }

                ImGui.SameLine();
                if (ImGuiComponents.IconButton(FontAwesomeIcon.Times))
                {
                    removeIndex = i;
                }
            }

            ImGui.EndTable();
        }

        if (removeIndex >= 0)
        {
            triggers.RemoveAt(removeIndex);
            plugin.SaveConfiguration();
        }

        UiKit.Section(Loc.T("GroupPoseCountdown.AddHeader"));
        ImGui.SetNextItemWidth(150f * UiKit.Scale);
        ImGui.InputTextWithHint("##groupPoseCountdownNewCodeword", Loc.T("GroupPoseCountdown.ColumnCodeword"), ref newCodeword, 100);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(200f * UiKit.Scale);
        ImGui.InputTextWithHint("##groupPoseCountdownNewCommand", Loc.T("GroupPoseCountdown.CommandInputHint"), ref newCommand, 200);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(100f * UiKit.Scale);
        DrawDelayInput("##groupPoseCountdownNewDelay", ref newDelayMs);
        ImGui.SameLine();
        var canAdd = !string.IsNullOrWhiteSpace(newCodeword) && !string.IsNullOrWhiteSpace(newCommand);
        using (ImRaii.Disabled(!canAdd))
        {
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Plus, Loc.T("GroupPoseCountdown.TriggerAdd")))
            {
                triggers.Add(new GroupPoseCountdownTrigger { Codeword = newCodeword.Trim(), Command = newCommand.Trim(), DelayMs = newDelayMs });
                newCodeword = string.Empty;
                newCommand = string.Empty;
                newDelayMs = 0;
                plugin.SaveConfiguration();
            }
        }
    }

    private static bool DrawDelayInput(string id, ref int delayMs)
    {
        var changed = ImGui.DragInt(id, ref delayMs, 10f, 0, GroupPoseCountdownService.MaxDelayMs, "%d ms", ImGuiSliderFlags.AlwaysClamp);
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(Loc.T("GroupPoseCountdown.DelayTooltip"));
        }

        return changed;
    }
}
