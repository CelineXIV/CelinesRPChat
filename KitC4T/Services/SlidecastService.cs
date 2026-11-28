using System;
using Dalamud.Plugin.Services;

namespace KitC4T.Services;

public readonly struct SlidecastState
{
    public required float RemainingSeconds { get; init; }

    public required float TotalSeconds { get; init; }

    public required float Progress01 { get; init; }

    public required string ActionName { get; init; }

    public required bool IsInSlidecastWindow { get; init; }
}

public sealed class SlidecastService
{
    private readonly IObjectTable objectTable;
    private readonly IDataManager dataManager;
    private uint cachedActionId = uint.MaxValue;
    private string cachedActionName = string.Empty;

    public SlidecastService(IObjectTable objectTable, IDataManager dataManager)
    {
        this.objectTable = objectTable;
        this.dataManager = dataManager;
    }

    public bool TryGetState(float thresholdSeconds, out SlidecastState state)
    {
        var player = objectTable.LocalPlayer;
        if (player == null || !player.IsCasting || player.TotalCastTime <= 0f)
        {
            state = default;
            return false;
        }

        var remaining = player.TotalCastTime - player.CurrentCastTime;
        var progress = player.CurrentCastTime / player.TotalCastTime;

        state = new SlidecastState
        {
            RemainingSeconds = remaining,
            TotalSeconds = player.TotalCastTime,
            Progress01 = System.Math.Clamp(progress, 0f, 1f),
            ActionName = ResolveActionName(player.CastActionId),
            IsInSlidecastWindow = remaining <= thresholdSeconds,
        };
        return true;
    }

    public static SlidecastState GetPreviewState(float thresholdSeconds)
    {
        const float loopSeconds = 2.5f;
        var elapsed = Environment.TickCount64 % (long)(loopSeconds * 1000) / 1000f;
        var remaining = loopSeconds - elapsed;

        return new SlidecastState
        {
            RemainingSeconds = remaining,
            TotalSeconds = loopSeconds,
            Progress01 = elapsed / loopSeconds,
            ActionName = "Preview",
            IsInSlidecastWindow = remaining <= thresholdSeconds,
        };
    }

    private string ResolveActionName(uint actionId)
    {
        if (actionId == cachedActionId)
        {
            return cachedActionName;
        }

        cachedActionId = actionId;
        cachedActionName = LookupActionName(actionId);
        return cachedActionName;
    }

    private string LookupActionName(uint actionId)
    {
        try
        {
            var sheet = dataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>();
            var row = sheet.GetRowOrDefault(actionId);
            return row?.Name.ExtractText() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }
}
