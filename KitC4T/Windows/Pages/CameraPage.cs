using System;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;

namespace KitC4T.Windows.Pages;

internal sealed class CameraPage
{
    private readonly Plugin plugin;

    public CameraPage(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Draw()
    {
        var c = plugin.Configuration;
        var camera = plugin.Camera;
        UiKit.PageHeader(FontAwesomeIcon.Video, Loc.T("Nav.Camera"), Loc.T("Camera.Description"));

        var enabled = c.CameraEnabled;
        if (UiKit.Toggle(Loc.T("Camera.Enable") + "##camEnable", ref enabled, Loc.T("Camera.EnableTooltip")))
        {
            camera.SetEnabled(enabled);
        }

        if (enabled && !plugin.FreecamCommandRegistered)
        {
            UiKit.Callout(FontAwesomeIcon.InfoCircle, UiKit.Warn, Loc.T("Camera.CommandTaken"));
        }

        using var disabled = ImRaii.Disabled(!enabled);

        if (enabled && !camera.HooksReady)
        {
            UiKit.Callout(FontAwesomeIcon.InfoCircle, UiKit.Warn, Loc.T("Camera.NotReady"));
        }

        UiKit.Section(Loc.T("Camera.FreecamHeader"));
        using (ImRaii.Disabled(!camera.FreecamAvailable))
        using (ImRaii.PushColor(ImGuiCol.Button, (camera.FreecamActive ? UiKit.Bad : UiKit.Accent) with { W = 0.7f }))
        {
            if (ImGuiComponents.IconButtonWithText(camera.FreecamActive ? FontAwesomeIcon.Stop : FontAwesomeIcon.Video, camera.FreecamActive ? Loc.T("Camera.FreecamStop") : Loc.T("Camera.FreecamStart")))
            {
                camera.ToggleFreecam();
            }
        }

        ImGui.SameLine();
        ImGui.TextDisabled("/freecam");
        UiKit.Hint(Loc.T("Camera.FreecamHint"));

        ImGui.SetNextItemWidth(UiKit.FieldWidth(220f));
        var speed = c.FreecamSpeed;
        if (ImGui.SliderFloat(Loc.T("Camera.Speed"), ref speed, 1f, 60f, "%.0f"))
        {
            c.FreecamSpeed = speed;
            plugin.SaveConfiguration();
        }

        if (ImGui.CollapsingHeader(Loc.T("Camera.KeysHeader")))
        {
            var keys = c.CameraKeys;
            Key(Loc.T("Camera.KeyForward"), keys.Forward, v => keys.Forward = v);
            Key(Loc.T("Camera.KeyBack"), keys.Back, v => keys.Back = v);
            Key(Loc.T("Camera.KeyLeft"), keys.Left, v => keys.Left = v);
            Key(Loc.T("Camera.KeyRight"), keys.Right, v => keys.Right = v);
            Key(Loc.T("Camera.KeyUp"), keys.Up, v => keys.Up = v);
            Key(Loc.T("Camera.KeyDown"), keys.Down, v => keys.Down = v);
            Key(Loc.T("Camera.KeyFast"), keys.Fast, v => keys.Fast = v);
            Key(Loc.T("Camera.KeySlow"), keys.Slow, v => keys.Slow = v);
            Key(Loc.T("Camera.KeyExit"), keys.Exit, v => keys.Exit = v);
        }

        UiKit.Section(Loc.T("Camera.CollisionHeader"));
        using (ImRaii.Disabled(!camera.NoClipAvailable))
        {
            var noClip = c.CameraNoClip;
            if (UiKit.Toggle(Loc.T("Camera.NoClip") + "##noclip", ref noClip, Loc.T("Camera.NoClipTooltip")))
            {
                c.CameraNoClip = noClip;
                camera.ApplyNoClip(noClip);
                plugin.SaveConfiguration();
            }
        }

        if (camera.OrbitTarget != null)
        {
            UiKit.Section(Loc.T("Camera.OrbitHeader"));
            UiKit.Hint(Loc.T("Camera.OrbitActive"));
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Times, Loc.T("Camera.OrbitStop")))
            {
                camera.SetOrbit(null);
            }
        }

        UiKit.Section(Loc.T("Camera.PresetsHeader"));
        DrawPresets();
    }

    private void DrawPresets()
    {
        var c = plugin.Configuration;
        var current = c.CameraPresets.Find(p => p.Id == c.CameraPresetId);
        ImGui.SetNextItemWidth(UiKit.FieldWidth(220f));
        using (var combo = ImRaii.Combo("##cameraPreset", current?.Name ?? Loc.T("Camera.GameDefault")))
        {
            if (combo)
            {
                if (ImGui.Selectable(Loc.T("Camera.GameDefault"), current == null))
                {
                    c.CameraPresetId = null;
                    plugin.SaveConfiguration();
                    plugin.Camera.ApplyPreset();
                }

                foreach (var preset in c.CameraPresets)
                {
                    if (ImGui.Selectable(preset.Name + "##" + preset.Id, preset == current))
                    {
                        c.CameraPresetId = preset.Id;
                        plugin.SaveConfiguration();
                        plugin.Camera.ApplyPreset();
                    }
                }
            }
        }

        ImGui.SameLine();
        if (ImGuiComponents.IconButton(FontAwesomeIcon.Plus))
        {
            var preset = new CameraPreset { Name = Loc.T("Camera.NewPreset", c.CameraPresets.Count + 1) };
            if (plugin.Camera.CurrentValues() is { } now)
            {
                preset.MinZoom = now.MinDistance;
                preset.MaxZoom = now.MaxDistance;
                preset.MinFoV = now.MinFoV;
                preset.MaxFoV = now.MaxFoV;
                preset.MinAngle = now.DirVMin;
                preset.MaxAngle = now.DirVMax;
            }

            c.CameraPresets.Add(preset);
            c.CameraPresetId = preset.Id;
            plugin.SaveConfiguration();
            plugin.Camera.ApplyPreset();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(Loc.T("Camera.NewPresetTooltip"));
        }

        if (current == null)
        {
            UiKit.Hint(Loc.T("Camera.PresetsHint"));
            return;
        }

        ImGui.SetNextItemWidth(UiKit.FieldWidth(220f));
        var name = current.Name;
        if (ImGui.InputText(Loc.T("Camera.PresetName"), ref name, 40))
        {
            current.Name = name;
            plugin.SaveConfiguration();
        }

        var changed = false;
        changed |= Range(Loc.T("Camera.Zoom"), current.MinZoom, current.MaxZoom, 0.5f, 80f, "%.1f", (min, max) => { current.MinZoom = min; current.MaxZoom = max; });
        changed |= Range(Loc.T("Camera.FoV"), current.MinFoV, current.MaxFoV, 0.2f, 1.6f, "%.2f", (min, max) => { current.MinFoV = min; current.MaxFoV = max; });
        changed |= Range(Loc.T("Camera.Angle"), current.MinAngle, current.MaxAngle, -1.569f, 1.569f, "%.2f", (min, max) => { current.MinAngle = min; current.MaxAngle = max; });
        if (changed)
        {
            plugin.SaveConfiguration();
            plugin.Camera.ApplyPreset();
        }

        if (UiKit.DangerButton(FontAwesomeIcon.TrashAlt, Loc.T("Camera.DeletePreset")))
        {
            c.CameraPresets.Remove(current);
            c.CameraPresetId = null;
            plugin.SaveConfiguration();
            plugin.Camera.ApplyPreset();
        }
    }

    private static bool Range(string label, float min, float max, float low, float high, string format, Action<float, float> set)
    {
        ImGui.SetNextItemWidth(UiKit.FieldWidth(260f));
        if (ImGui.DragFloatRange2(label, ref min, ref max, 0.01f, low, high, format, format, ImGuiSliderFlags.AlwaysClamp))
        {
            set(min, max);
            return true;
        }

        return false;
    }

    private static readonly VirtualKey[] KeyNames = Enum.GetValues<VirtualKey>().Where(k => k != VirtualKey.NO_KEY).Distinct().ToArray();

    private static string KeyName(VirtualKey key) => key switch
    {
        VirtualKey.SPACE => Loc.T("Camera.KeySpace"),
        VirtualKey.SHIFT => Loc.T("Camera.KeyShift"),
        VirtualKey.CONTROL => Loc.T("Camera.KeyControl"),
        VirtualKey.MENU => "Alt",
        VirtualKey.ESCAPE => "Esc",
        VirtualKey.RETURN => Loc.T("Camera.KeyEnter"),
        VirtualKey.TAB => "Tab",
        VirtualKey.BACK => Loc.T("Camera.KeyBackspace"),
        VirtualKey.UP => Loc.T("Camera.KeyArrowUp"),
        VirtualKey.DOWN => Loc.T("Camera.KeyArrowDown"),
        VirtualKey.LEFT => Loc.T("Camera.KeyArrowLeft"),
        VirtualKey.RIGHT => Loc.T("Camera.KeyArrowRight"),
        >= VirtualKey.NUMPAD0 and <= VirtualKey.NUMPAD9 => "Num " + (key - VirtualKey.NUMPAD0),
        >= VirtualKey.KEY_0 and <= VirtualKey.KEY_9 => ((int)(key - VirtualKey.KEY_0)).ToString(),
        _ => key.ToString(),
    };

    private void Key(string label, int value, Action<int> set)
    {
        var current = value is > 0 and <= ushort.MaxValue && Enum.IsDefined((VirtualKey)value) ? KeyName((VirtualKey)value) : "-";
        ImGui.SetNextItemWidth(160f * UiKit.Scale);
        using var combo = ImRaii.Combo(label + "##key" + label, value == 0 ? "-" : current);
        if (!combo)
        {
            return;
        }

        if (ImGui.Selectable("-", value == 0))
        {
            set(0);
            plugin.SaveConfiguration();
        }

        foreach (var key in KeyNames)
        {
            if (ImGui.Selectable(KeyName(key) + "##" + (int)key, (int)key == value))
            {
                set((int)key);
                plugin.SaveConfiguration();
            }
        }
    }
}
