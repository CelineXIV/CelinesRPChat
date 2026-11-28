using System;
using System.IO;
using System.Numerics;
using Dalamud.Plugin;
using Newtonsoft.Json.Linq;

namespace KitC4T.Services;

internal static class SettingsImport
{
    public static string? RadarSourceFile(IDalamudPluginInterface pi)
    {
        var path = Path.Combine(pi.ConfigDirectory.Parent?.FullName ?? string.Empty, "TargetPyon.json");
        return File.Exists(path) ? path : null;
    }

    public static string? CameraSourceFile(IDalamudPluginInterface pi)
    {
        var path = Path.Combine(pi.ConfigDirectory.Parent?.FullName ?? string.Empty, "PyonCam.json");
        return File.Exists(path) ? path : null;
    }

    public static bool ImportRadar(IDalamudPluginInterface pi, Configuration c)
    {
        if (RadarSourceFile(pi) is not { } file)
        {
            return false;
        }

        var j = JObject.Parse(File.ReadAllText(file));
        c.TargetRadarEnabled = true;
        c.TargetRadarOverlayVisible = Bool(j, "OverlayVisible", c.TargetRadarOverlayVisible);
        c.TargetRadarIncludeSoftTarget = Bool(j, "IncludeSoftTarget", c.TargetRadarIncludeSoftTarget);
        c.TargetRadarClickThrough = Bool(j, "ClickThrough", c.TargetRadarClickThrough);
        c.TargetRadarBypassCtrl = Bool(j, "ClickThroughBypassCtrl", c.TargetRadarBypassCtrl);
        c.TargetRadarBypassShift = Bool(j, "ClickThroughBypassShift", c.TargetRadarBypassShift);
        c.TargetRadarBypassAlt = Bool(j, "ClickThroughBypassAlt", c.TargetRadarBypassAlt);
        c.TargetRadarLockPosition = Bool(j, "LockPosition", c.TargetRadarLockPosition);
        c.TargetRadarTargetClick = Int(j, "TargetClickButton", c.TargetRadarTargetClick);
        c.TargetRadarRemoveClick = Int(j, "RemoveClickButton", c.TargetRadarRemoveClick);
        c.TargetRadarPlateClick = Int(j, "PlateClickButton", c.TargetRadarPlateClick);
        c.TargetRadarInspectClick = Int(j, "InspectClickButton", c.TargetRadarInspectClick);
        c.TargetRadarContextClick = Int(j, "ContextClickButton", c.TargetRadarContextClick);
        c.TargetRadarChatAlert = Bool(j, "ChatAlert", c.TargetRadarChatAlert);
        c.TargetRadarSoundId = Int(j, "SoundID", c.TargetRadarSoundId);
        c.TargetRadarAlertOutsideDuty = Bool(j, "NoDutyAllyAlert", c.TargetRadarAlertOutsideDuty);
        c.TargetRadarAlertPvEAlly = Bool(j, "PvEAllyAlert", c.TargetRadarAlertPvEAlly);
        c.TargetRadarAlertPvPAlly = Bool(j, "PvPAllyAlert", c.TargetRadarAlertPvPAlly);
        c.TargetRadarAlertPvPEnemy = Bool(j, "PvPEnemyAlert", c.TargetRadarAlertPvPEnemy);
        c.TargetRadarOnlyNearby = Bool(j, "OnlyShowNearbyPlayers", c.TargetRadarOnlyNearby);
        c.TargetRadarShowTheirTarget = Int(j, "ShowTarget", 1) != 0;
        c.TargetRadarMaxPlayers = Int(j, "MaxPlayers", c.TargetRadarMaxPlayers);
        c.TargetRadarUpdateMs = Int(j, "UpdateMs", c.TargetRadarUpdateMs);
        c.TargetRadarDisplaySeconds = Int(j, "DisplayTime", c.TargetRadarDisplaySeconds);
        c.TargetRadarWidth = Float(j, "OverlayWidth", c.TargetRadarWidth);
        c.TargetRadarHeight = Float(j, "OverlayHeight", c.TargetRadarHeight);
        c.TargetRadarBackgroundOpacity = Float(j, "OverlayBGOpacity", c.TargetRadarBackgroundOpacity);
        c.TargetRadarFontSize = Float(j, "FontSize", c.TargetRadarFontSize);
        c.TargetRadarFontScale = Float(j, "FontScale", c.TargetRadarFontScale);
        c.TargetRadarFontOutline = Int(j, "FontOutline", 1) != 0;
        c.TargetRadarMarkerSize = Float(j, "MarkerSize", c.TargetRadarMarkerSize);
        c.TargetRadarMarkerOnHoverOnly = Bool(j, "OnlyShowMarkerOnHover", c.TargetRadarMarkerOnHoverOnly);
        c.TargetRadarMarkerColour = Color(j, "MarkerColour", c.TargetRadarMarkerColour);
        c.TargetRadarTargetColour = Color(j, "TargetColour", c.TargetRadarTargetColour);
        c.TargetRadarOutlineColour = Color(j, "OutlineColour", c.TargetRadarOutlineColour);
        c.TargetRadarNoTargetColour = Color(j, "NoTargetColour", c.TargetRadarNoTargetColour);
        c.TargetRadarNoTargetOutlineColour = Color(j, "NoTargetOutlineColour", c.TargetRadarNoTargetOutlineColour);
        c.TargetRadarTheirTargetColour = Color(j, "PlayersTargetColour", c.TargetRadarTheirTargetColour);
        c.TargetRadarTheirTargetOutlineColour = Color(j, "PlayersTargetOutlineColour", c.TargetRadarTheirTargetOutlineColour);
        c.TargetRadarCurrentFormat = Str(j, "CurrentTargetFormat", c.TargetRadarCurrentFormat);
        c.TargetRadarPreviousFormat = Str(j, "PreviousTargetFormat", c.TargetRadarPreviousFormat);
        c.TargetRadarTheirTargetFormat = Str(j, "PlayersTargetFormat", c.TargetRadarTheirTargetFormat);
        c.TargetRadarTheirTargetIndent = Float(j, "PlayersTargetIndent", c.TargetRadarTheirTargetIndent);
        c.TargetRadarDirLeft = Str(j, "CustomDirLeft", c.TargetRadarDirLeft);
        c.TargetRadarDirRight = Str(j, "CustomDirRight", c.TargetRadarDirRight);
        c.TargetRadarDirBoth = Str(j, "CustomDirBoth", c.TargetRadarDirBoth);
        c.TargetRadarImportOffered = true;
        return true;
    }

    public static bool ImportCamera(IDalamudPluginInterface pi, Configuration c)
    {
        if (CameraSourceFile(pi) is not { } file)
        {
            return false;
        }

        var j = JObject.Parse(File.ReadAllText(file));
        c.CameraNoClip = Bool(j, "EnableCameraNoClippy", c.CameraNoClip);
        if (j["Keybinds"] is JObject keys)
        {
            c.CameraKeys.Forward = Int(keys, "Forward", c.CameraKeys.Forward);
            c.CameraKeys.Back = Int(keys, "Back", c.CameraKeys.Back);
            c.CameraKeys.Left = Int(keys, "Left", c.CameraKeys.Left);
            c.CameraKeys.Right = Int(keys, "Right", c.CameraKeys.Right);
            c.CameraKeys.Up = Int(keys, "Ascend", c.CameraKeys.Up);
            c.CameraKeys.Down = Int(keys, "Descend", c.CameraKeys.Down);
            c.CameraKeys.Fast = Int(keys, "Fast_Speed", c.CameraKeys.Fast);
            c.CameraKeys.Slow = Int(keys, "Slow_Speed", c.CameraKeys.Slow);
        }

        c.CameraImportOffered = true;
        c.CameraEnabled = true;
        return true;
    }

    private static bool Bool(JObject j, string key, bool fallback) => j[key]?.Type == JTokenType.Boolean ? (bool)j[key]! : fallback;

    private static int Int(JObject j, string key, int fallback) => j[key]?.Type is JTokenType.Integer or JTokenType.Float ? (int)j[key]! : fallback;

    private static float Float(JObject j, string key, float fallback) => j[key]?.Type is JTokenType.Integer or JTokenType.Float ? (float)j[key]! : fallback;

    private static string Str(JObject j, string key, string fallback) => j[key]?.Type == JTokenType.String ? (string)j[key]! : fallback;

    private static Vector4 Color(JObject j, string key, Vector4 fallback) =>
        j[key] is JObject c ? new Vector4((float?)c["X"] ?? fallback.X, (float?)c["Y"] ?? fallback.Y, (float?)c["Z"] ?? fallback.Z, (float?)c["W"] ?? fallback.W) : fallback;
}
