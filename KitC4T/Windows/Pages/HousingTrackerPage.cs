using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;
using KitC4T.Services.HousingTracker;

namespace KitC4T.Windows.Pages;

internal sealed class HousingTrackerPage
{
    private static readonly TimeSpan EntryLength = TimeSpan.FromDays(5);
    private static readonly TimeSpan ResultsLength = TimeSpan.FromDays(4);

    private static readonly Vector4 EntryColor = new(0.35f, 0.85f, 0.55f, 1f);
    private static readonly Vector4 ResultsColor = new(0.45f, 0.7f, 1f, 1f);
    private static readonly Vector4 NeutralColor = new(0.6f, 0.62f, 0.7f, 1f);
    private static readonly Vector4 CardBg = new(1f, 1f, 1f, 0.035f);
    private static readonly Vector4 CardBorder = new(1f, 1f, 1f, 0.08f);

    private readonly Plugin plugin;
    private readonly HousingTrackerService service;

    private HousingTrackerResult? result;
    private Task<HousingTrackerResult?>? pendingTask;
    private CancellationTokenSource? pendingCts;
    private string? statusMessage;
    private bool statusIsError;
    private DateTime? lastUpdated;
    private bool autoLoaded;
    private string? copiedKey;
    private long copiedAt;

    private string? savedSignature;
    private string presetName = string.Empty;

    private HousingFilterPreset F => plugin.Configuration.HousingFilter;

    private List<string> districts => F.Districts;

    private List<HouseSize> sizes => F.Sizes;

    private bool ownerFc
    {
        get => F.Fc;
        set => F.Fc = value;
    }

    private bool ownerPrivate
    {
        get => F.Private;
        set => F.Private = value;
    }

    private int cycleFilter
    {
        get => F.Cycle;
        set => F.Cycle = value;
    }

    public HousingTrackerPage(Plugin plugin, HousingTrackerService service)
    {
        this.plugin = plugin;
        this.service = service;
    }

    private static float S => UiKit.Scale;

    public void Draw()
    {
        PollPendingTask();
        if (!autoLoaded && pendingTask == null && plugin.IsLoggedIn)
        {
            autoLoaded = true;
            StartFetch();
        }

        DrawWorldCard();
        if (result != null)
        {
            DrawPhaseCard(result.Plots);
        }

        DrawEntriesCard();

        UiKit.Status(statusMessage, statusIsError);

        if (result == null)
        {
            UiKit.Hint(pendingTask != null ? Loc.T("HousingTracker.Fetching") : Loc.T("HousingTracker.NoDataYet"));
            return;
        }

        if (result.Plots.Count == 0)
        {
            UiKit.Callout(FontAwesomeIcon.Home, NeutralColor, Loc.T("HousingTracker.NoPlotsOpen"));
            return;
        }

        var filtered = Filter(result.Plots);
        DrawFilterCard(result.Plots, filtered.Count);

        if (filtered.Count == 0)
        {
            UiKit.Hint(Loc.T("HousingTracker.NothingMatches"));
            return;
        }

        if (plugin.Configuration.HousingListView)
        {
            DrawList(filtered);
        }
        else
        {
            DrawGrid(filtered);
        }

        ImGui.Spacing();
        UiKit.Hint(Loc.T("HousingTracker.Source"));
        DrawTrackingSettings();
        PersistFilters();
    }

    private void DrawTrackingSettings()
    {
        UiKit.Section(Loc.T("HousingEntries.Title"));
        var config = plugin.Configuration;
        var detect = config.HousingDetectEntries;
        if (UiKit.Toggle(Loc.T("Settings.HousingDetect") + "##housingDetect", ref detect))
        {
            config.HousingDetectEntries = detect;
            plugin.SaveConfiguration();
        }

        var remind = config.HousingEntryReminders;
        if (UiKit.Toggle(Loc.T("Settings.HousingReminders") + "##housingRemind", ref remind))
        {
            config.HousingEntryReminders = remind;
            plugin.SaveConfiguration();
        }
    }

    private void PersistFilters()
    {
        var signature = F.Signature();
        if (savedSignature == null)
        {
            savedSignature = signature;
            return;
        }

        if (signature != savedSignature)
        {
            savedSignature = signature;
            plugin.SaveConfiguration();
        }
    }

    private void DrawList(List<HousingPlotRow> plots)
    {
        const ImGuiTableFlags flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.PadOuterX | ImGuiTableFlags.SizingStretchProp;
        if (!ImGui.BeginTable("##housingList", 8, flags))
        {
            return;
        }

        ImGui.TableSetupColumn(Loc.T("HousingTracker.ColumnDistrict"), ImGuiTableColumnFlags.WidthStretch, 1.4f);
        ImGui.TableSetupColumn(Loc.T("HousingTracker.LocationLabel"), ImGuiTableColumnFlags.WidthStretch, 1.2f);
        ImGui.TableSetupColumn(Loc.T("HousingTracker.ColumnSize"), ImGuiTableColumnFlags.WidthStretch, 0.7f);
        ImGui.TableSetupColumn(Loc.T("HousingTracker.AvailableTo"), ImGuiTableColumnFlags.WidthStretch, 0.8f);
        ImGui.TableSetupColumn(Loc.T("HousingTracker.ColumnPrice"), ImGuiTableColumnFlags.WidthStretch, 0.9f);
        ImGui.TableSetupColumn(Loc.T("HousingTracker.InterestLabel"), ImGuiTableColumnFlags.WidthStretch, 1.6f);
        ImGui.TableSetupColumn(Loc.T("HousingTracker.LotteryLabel"), ImGuiTableColumnFlags.WidthStretch, 1.1f);
        ImGui.TableSetupColumn(string.Empty, ImGuiTableColumnFlags.WidthFixed, ImGui.GetFrameHeight() * (plugin.Lifestream.Available ? 3f : 2f) + ImGui.GetStyle().ItemSpacing.X * 2f);
        ImGui.TableHeadersRow();

        foreach (var plot in plots)
        {
            var key = $"{plot.DistrictName}-{plot.WardNumber}-{plot.PlotNumber}";
            using var id = ImRaii.PushId(key);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            var color = DistrictColor(plot.DistrictName);
            var start = ImGui.GetCursorScreenPos();
            if (ImGui.Selectable("##row", copiedKey == key && Environment.TickCount64 - copiedAt < 1500, ImGuiSelectableFlags.SpanAllColumns | ImGuiSelectableFlags.AllowItemOverlap))
            {
                ImGui.SetClipboardText($"{plot.DistrictName} {Loc.T("HousingTracker.ColumnWard")} {plot.WardNumber + 1}, {Loc.T("HousingTracker.ColumnPlot")} {plot.PlotNumber + 1}");
                copiedKey = key;
                copiedAt = Environment.TickCount64;
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(Loc.T("HousingTracker.ClickToCopy"));
            }

            var dot = 4f * S;
            ImGui.GetWindowDrawList().AddCircleFilled(start + new Vector2(dot, ImGui.GetTextLineHeight() / 2f), dot, ImGui.GetColorU32(color));
            ImGui.SameLine(0, 0);
            ImGui.SetCursorScreenPos(start + new Vector2(dot * 2f + 6f * S, 0f));
            ImGui.TextUnformatted(plot.DistrictName);

            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{Loc.T("HousingTracker.WardShort")} {plot.WardNumber + 1}  ·  {Loc.T("HousingTracker.PlotShort")} {plot.PlotNumber + 1}");

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(SizeLabel(plot.Size));

            ImGui.TableNextColumn();
            ImGui.TextDisabled(OwnerShort(plot));

            ImGui.TableNextColumn();
            ImGui.TextColored(UiKit.Glow, FormatPrice(plot.Price));

            ImGui.TableNextColumn();
            var (interest, interestColor) = Interest(plot);
            ImGui.TextColored(interestColor, interest);

            ImGui.TableNextColumn();
            var (cycle, cycleColor) = Cycle(plot);
            ImGui.TextColored(cycleColor, cycle);

            ImGui.TableNextColumn();
            var listEntered = result != null && plugin.Lottery.IsEntered(result.WorldName, plot.DistrictName, plot.WardNumber, plot.PlotNumber);
            using (ImRaii.PushColor(ImGuiCol.Text, UiKit.Warn, listEntered))
            {
                if (ImGuiComponents.IconButton(FontAwesomeIcon.Ticket) && result != null)
                {
                    plugin.Lottery.Toggle(result.WorldName, plot.DistrictName, plot.WardNumber, plot.PlotNumber, plot.Price, plot.LottoPhase == LotteryPhase.EntryOpen ? plot.LottoPhaseUntil : null);
                }
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(listEntered ? Loc.T("HousingEntries.UnmarkTooltip") : Loc.T("HousingEntries.MarkTooltip"));
            }

            ImGui.SameLine();
            if (plugin.Lifestream.Available)
            {
                if (ImGuiComponents.IconButton(FontAwesomeIcon.Route))
                {
                    Travel(plot);
                }

                if (ImGui.IsItemHovered())
                {
                    ImGui.SetTooltip(Loc.T("HousingTracker.TravelTooltip"));
                }

                ImGui.SameLine();
            }

            if (plugin.PlotLocator.CanLocate(plot.DistrictName, plot.PlotNumber))
            {
                if (ImGuiComponents.IconButton(FontAwesomeIcon.MapMarkerAlt))
                {
                    plugin.PlotLocator.Open(plot.DistrictName, plot.PlotNumber);
                }

                if (ImGui.IsItemHovered())
                {
                    ImGui.SetTooltip(Loc.T("HousingTracker.MapTooltip"));
                }
            }
        }

        ImGui.EndTable();
    }

    private static string OwnerShort(HousingPlotRow plot)
    {
        var fc = plot.PurchaseSystem.HasFlag(PurchaseSystem.FreeCompany);
        var individual = plot.PurchaseSystem.HasFlag(PurchaseSystem.Individual);
        return fc && individual ? Loc.T("HousingTracker.OwnerFcShort") + " / " + Loc.T("HousingTracker.OwnerPrivate") : fc ? Loc.T("HousingTracker.OwnerFcShort") : Loc.T("HousingTracker.OwnerPrivate");
    }

    private void Card(string id, Vector4? accent, Action<Vector2, float> content)
    {
        var drawList = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var pad = 16f * S;
        var inset = accent != null ? 4f * S : 0f;
        drawList.ChannelsSplit(2);
        drawList.ChannelsSetCurrent(1);
        ImGui.SetCursorScreenPos(start + new Vector2(pad + inset, pad));
        using (ImRaii.PushId(id))
        {
            ImGui.BeginGroup();
            content(ImGui.GetCursorScreenPos(), width - pad * 2f - inset);
            ImGui.EndGroup();
        }

        var end = new Vector2(start.X + width, ImGui.GetItemRectMax().Y + pad);
        drawList.ChannelsSetCurrent(0);
        var rounding = 10f * S;
        drawList.AddRectFilled(start, end, ImGui.GetColorU32(CardBg), rounding);
        drawList.AddRect(start, end, ImGui.GetColorU32(CardBorder), rounding);
        if (accent is { } color)
        {
            drawList.AddRectFilled(start, new Vector2(start.X + 4f * S, end.Y), ImGui.GetColorU32(color), rounding, ImDrawFlags.RoundCornersLeft);
        }

        drawList.ChannelsMerge();
        ImGui.SetCursorScreenPos(new Vector2(start.X, end.Y + 10f * S));
        ImGui.Dummy(Vector2.Zero);
    }

    private static void SmallCaps(string text)
    {
        ImGui.TextColored(UiKit.Muted, text.ToUpperInvariant());
    }

    private void DrawEntriesCard()
    {
        var entries = plugin.Configuration.HousingEntries;
        var detect = plugin.Configuration.HousingDetectEntries;
        if (entries.Count == 0)
        {
            return;
        }

        Card("entries", UiKit.Warn, (origin, width) =>
        {
            using (plugin.NavFont?.Push())
            {
                ImGui.TextColored(UiKit.Warn, Loc.T("HousingEntries.Title").ToUpperInvariant());
            }

            ImGui.Spacing();
            HousingLotteryEntry? remove = null;
            var now = DateTimeOffset.Now;
            foreach (var entry in entries)
            {
                using var id = ImRaii.PushId(entry.World + entry.District + entry.Ward + "-" + entry.Plot);
                var rowY = ImGui.GetCursorScreenPos().Y;
                var drawList = ImGui.GetWindowDrawList();
                var dot = 4f * S;
                ImGui.AlignTextToFramePadding();
                drawList.AddCircleFilled(new Vector2(origin.X + dot, rowY + ImGui.GetFrameHeight() / 2f), dot, ImGui.GetColorU32(DistrictColor(entry.District)));
                ImGui.SetCursorScreenPos(new Vector2(origin.X + dot * 2f + 8f * S, rowY));
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(Services.HousingTracker.LotteryTracker.Address(entry.District, entry.Ward, entry.Plot));
                ImGui.SameLine();
                ImGui.TextDisabled("·  " + entry.World);

                var (status, statusColor) = EntryStatus(entry, now);
                ImGui.SameLine(0, 16f * S);
                ImGui.TextColored(statusColor, status);

                var buttons = ImGui.GetFrameHeight() * 3f + ImGui.GetStyle().ItemSpacing.X * 2f;
                ImGui.SameLine(origin.X + width - buttons - ImGui.GetWindowPos().X + ImGui.GetScrollX());
                using (ImRaii.Disabled(!plugin.Lifestream.Available))
                {
                    if (ImGuiComponents.IconButton(FontAwesomeIcon.Route))
                    {
                        if (!plugin.Lifestream.GoToPlot(entry.World, entry.District, entry.Ward + 1, entry.Plot + 1))
                        {
                            statusMessage = Loc.T("HousingTracker.TravelFailed");
                            statusIsError = true;
                        }
                    }
                }

                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                {
                    ImGui.SetTooltip(plugin.Lifestream.Available ? Loc.T("HousingTracker.TravelTooltip") : Loc.T("HousingEntries.NeedsLifestream"));
                }

                ImGui.SameLine();
                if (ImGuiComponents.IconButton(FontAwesomeIcon.MapMarkerAlt))
                {
                    plugin.PlotLocator.Open(entry.District, entry.Plot);
                }

                if (ImGui.IsItemHovered())
                {
                    ImGui.SetTooltip(Loc.T("HousingTracker.MapTooltip"));
                }

                ImGui.SameLine();
                if (ImGuiComponents.IconButton(FontAwesomeIcon.Times))
                {
                    remove = entry;
                }

                if (ImGui.IsItemHovered())
                {
                    ImGui.SetTooltip(Loc.T("HousingEntries.Remove"));
                }
            }

            if (remove != null)
            {
                plugin.Lottery.Remove(remove);
            }

            ImGui.Spacing();
            UiKit.Hint(detect ? Loc.T("HousingEntries.Hint") : Loc.T("HousingEntries.HintManual"));
        });
    }

    private static (string Text, Vector4 Color) EntryStatus(HousingLotteryEntry entry, DateTimeOffset now)
    {
        if (entry.EntryPhaseEnd is not { } entryEnd)
        {
            return (Loc.T("HousingEntries.StatusEntry"), EntryColor);
        }

        var resultsEnd = entryEnd + ResultsLength;
        if (now < entryEnd)
        {
            return (Loc.T("HousingEntries.StatusWaiting", entryEnd.LocalDateTime.ToString("ddd HH:mm", Loc.Culture)), EntryColor);
        }

        if (now < resultsEnd)
        {
            return (Loc.T("HousingEntries.StatusCollect", Ago(resultsEnd - now), resultsEnd.LocalDateTime.ToString("ddd HH:mm", Loc.Culture)), UiKit.Warn);
        }

        return (Loc.T("HousingEntries.StatusExpired"), UiKit.Muted);
    }

    private void DrawWorldCard()
    {
        Card("world", null, (origin, width) =>
        {
            var region = result == null ? string.Empty : string.Join("  ·  ", new[] { result.DataCenterName, result.RegionName }.Where(v => !string.IsNullOrEmpty(v)));
            SmallCaps(region.Length == 0 ? Loc.T("Nav.HousingTracker") : region);
            using (plugin.HeadingFont?.Push())
            {
                ImGui.TextUnformatted(result?.WorldName ?? Loc.T("Nav.HousingTracker"));
            }

            if (result != null)
            {
                var open = result.Plots.Count(p => p.LottoPhase == LotteryPhase.EntryOpen);
                Pill(Loc.T("HousingTracker.OpenThisCycle", open), open > 0 ? EntryColor : NeutralColor);
                ImGui.SameLine(0, 8f * S);
                Pill(Loc.T("HousingTracker.FreeTotal", result.Plots.Count), UiKit.Accent);
            }

            var after = ImGui.GetCursorScreenPos();
            var busy = pendingTask != null;
            var label = busy ? Loc.T("HousingTracker.Fetching") : Loc.T("HousingTracker.FetchButton");
            var buttonWidth = ImGuiComponents.GetIconButtonWithTextWidth(FontAwesomeIcon.Sync, label);
            ImGui.SetCursorScreenPos(new Vector2(origin.X + width - buttonWidth, origin.Y + 8f * S));
            using (ImRaii.Disabled(busy))
            {
                if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Sync, label))
                {
                    StartFetch();
                }
            }

            if (lastUpdated is { } updated)
            {
                var text = Loc.T("HousingTracker.UpdatedAgo", Ago(DateTime.Now - updated));
                var textWidth = ImGui.CalcTextSize(text).X;
                ImGui.SetCursorScreenPos(new Vector2(origin.X + width - textWidth, ImGui.GetCursorScreenPos().Y + 2f * S));
                ImGui.TextDisabled(text);
            }

            ImGui.SetCursorScreenPos(new Vector2(origin.X, MathF.Max(after.Y, ImGui.GetCursorScreenPos().Y)));
            ImGui.Dummy(Vector2.Zero);
        });
    }

    private void DrawPhaseCard(List<HousingPlotRow> plots)
    {
        LotteryPhase? current = plots.Any(p => p.LottoPhase == LotteryPhase.EntryOpen)
            ? LotteryPhase.EntryOpen
            : plots.Any(p => p.LottoPhase == LotteryPhase.Results) ? LotteryPhase.Results : null;
        var ends = plots.Where(p => p.LottoPhaseUntil != null && (current == null || p.LottoPhase == current)).Select(p => p.LottoPhaseUntil!.Value).ToList();
        if (ends.Count == 0)
        {
            return;
        }

        var entry = current == LotteryPhase.EntryOpen;
        var color = entry ? EntryColor : ResultsColor;
        var phaseEnd = ends.Max();
        if (current == LotteryPhase.EntryOpen)
        {
            plugin.Lottery.FillPhaseEnds(phaseEnd);
        }
        else if (current == LotteryPhase.Results)
        {
            plugin.Lottery.FillPhaseEnds(phaseEnd - ResultsLength);
        }

        Card("phase", color, (origin, width) =>
        {
            var drawList = ImGui.GetWindowDrawList();
            var countdownWidth = MathF.Min(400f * S, width * 0.55f);
            var textWidth = MathF.Max(140f * S, width - countdownWidth - 20f * S);
            using (plugin.HeadingFont?.Push())
            {
                var height = ImGui.GetTextLineHeight();
                var dot = 4f * S;
                var center = ImGui.GetCursorScreenPos() + new Vector2(dot * 2f, height / 2f);
                drawList.AddCircleFilled(center, dot * 2f, ImGui.GetColorU32(color with { W = 0.2f }));
                drawList.AddCircleFilled(center, dot, ImGui.GetColorU32(color));
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + dot * 4f + 8f * S);
                ImGui.TextUnformatted(entry ? Loc.T("HousingTracker.Phase.EntryOpen") : Loc.T("HousingTracker.Phase.Results"));
            }

            using (ImRaii.TextWrapPos(ImGui.GetCursorPosX() + textWidth))
            {
                ImGui.TextDisabled(entry ? Loc.T("HousingTracker.PhaseEntryText") : Loc.T("HousingTracker.PhaseResultsText"));
            }

            var bottom = ImGui.GetCursorScreenPos().Y;
            var now = DateTimeOffset.Now;
            var second = phaseEnd + (entry ? ResultsLength : EntryLength);
            var x = origin.X + width - countdownWidth;
            var y = Countdown(drawList, new Vector2(x, origin.Y), countdownWidth, entry ? Loc.T("HousingTracker.UntilEntryEnds") : Loc.T("HousingTracker.UntilResultsEnds"), phaseEnd - now, ImGui.GetColorU32(ImGuiCol.Text), phaseEnd);
            y = Countdown(drawList, new Vector2(x, y + 4f * S), countdownWidth, entry ? Loc.T("HousingTracker.UntilResultsEndAfter") : Loc.T("HousingTracker.UntilNextEntryEnds"), second - now, ImGui.GetColorU32(UiKit.Muted), second);
            ImGui.SetCursorScreenPos(new Vector2(origin.X, MathF.Max(bottom, y)));
            ImGui.Dummy(Vector2.Zero);
        });
    }

    private float Countdown(ImDrawListPtr drawList, Vector2 at, float width, string label, TimeSpan left, uint color, DateTimeOffset when)
    {
        if (left < TimeSpan.Zero)
        {
            left = TimeSpan.Zero;
        }

        var parts = new List<(string Value, string Unit)>();
        if (left.TotalDays >= 1)
        {
            parts.Add((((int)left.TotalDays).ToString(), Loc.T("HousingTracker.UnitDay")));
        }

        parts.Add((left.Hours.ToString(), "h"));
        parts.Add((left.Minutes.ToString("00"), "m"));

        var unitWidths = parts.Select(p => ImGui.CalcTextSize(p.Unit).X).ToArray();
        float valueHeight;
        float[] valueWidths;
        using (plugin.HeadingFont?.Push())
        {
            valueHeight = ImGui.GetTextLineHeight();
            valueWidths = parts.Select(p => ImGui.CalcTextSize(p.Value).X).ToArray();
        }

        var gap = 10f * S;
        var slot = 0f;
        using (plugin.HeadingFont?.Push())
        {
            slot = ImGui.CalcTextSize("00").X;
        }

        var total = 0f;
        for (var i = 0; i < parts.Count; i++)
        {
            total += MathF.Max(valueWidths[i], slot) + 2f * S + unitWidths[i] + (i > 0 ? gap : 0f);
        }

        var x = at.X + width - total;
        var labelSize = ImGui.CalcTextSize(label);
        var labelPos = new Vector2(MathF.Max(at.X, x - labelSize.X - 20f * S), at.Y + (valueHeight - labelSize.Y) / 2f);
        drawList.AddText(labelPos, ImGui.GetColorU32(UiKit.Muted), label);
        if (ImGui.IsMouseHoveringRect(new Vector2(labelPos.X, at.Y), new Vector2(at.X + width, at.Y + valueHeight)))
        {
            ImGui.SetTooltip(when.LocalDateTime.ToString("dddd, dd.MM.yyyy HH:mm", Loc.Culture));
        }

        for (var i = 0; i < parts.Count; i++)
        {
            var cell = MathF.Max(valueWidths[i], slot);
            using (plugin.HeadingFont?.Push())
            {
                drawList.AddText(new Vector2(x + cell - valueWidths[i], at.Y), color, parts[i].Value);
            }

            x += cell + 2f * S;
            drawList.AddText(new Vector2(x, at.Y + valueHeight - ImGui.GetTextLineHeight() - 3f * S), ImGui.GetColorU32(UiKit.Muted), parts[i].Unit);
            x += unitWidths[i] + gap;
        }

        return at.Y + valueHeight;
    }

    private void DrawFilterCard(List<HousingPlotRow> plots, int shown)
    {
        Card("filters", null, (origin, width) =>
        {
            var first = true;
            foreach (var district in plots.Select(p => p.DistrictName).Distinct().OrderBy(DistrictOrder))
            {
                var count = plots.Count(p => p.DistrictName == district);
                if (!first)
                {
                    ImGui.SameLine(0, 6f * S);
                    if (ImGui.GetCursorScreenPos().X + DistrictChipWidth(district, count) > origin.X + width)
                    {
                        ImGui.NewLine();
                    }
                }

                first = false;
                if (DistrictChip(district, count, districts.Contains(district)))
                {
                    Toggle(districts, district);
                }
            }

            ImGui.Spacing();
            ImGui.Spacing();
            var groupGap = 22f * S;
            var rowY = ImGui.GetCursorScreenPos().Y;
            var x = origin.X;
            var rowBottom = rowY;

            void Place(float groupWidth)
            {
                if (x > origin.X && x + groupWidth > origin.X + width)
                {
                    x = origin.X;
                    rowY = rowBottom + 8f * S;
                }
            }

            var sizeItems = new (string, bool, Action)[]
            {
                (Loc.T("HousingTracker.Size.Small"), sizes.Contains(HouseSize.Small), () => Toggle(sizes, HouseSize.Small)),
                (Loc.T("HousingTracker.Size.Medium"), sizes.Contains(HouseSize.Medium), () => Toggle(sizes, HouseSize.Medium)),
                (Loc.T("HousingTracker.Size.Large"), sizes.Contains(HouseSize.Large), () => Toggle(sizes, HouseSize.Large)),
            };
            var ownerItems = new (string, bool, Action)[]
            {
                (Loc.T("HousingTracker.OwnerFcShort"), ownerFc, () => ownerFc = !ownerFc),
                (Loc.T("HousingTracker.OwnerPrivate"), ownerPrivate, () => ownerPrivate = !ownerPrivate),
            };
            var cycleItems = new (string, bool, Action)[]
            {
                (Loc.T("HousingTracker.FilterAll"), cycleFilter == 0, () => cycleFilter = 0),
                (Loc.T("HousingTracker.ThisCycle"), cycleFilter == 1, () => cycleFilter = 1),
                (Loc.T("HousingTracker.NextCycle"), cycleFilter == 2, () => cycleFilter = 2),
            };

            var viewItems = new (string, bool, Action)[]
            {
                (Loc.T("HousingTracker.ViewTiles"), !plugin.Configuration.HousingListView, () => SetListView(false)),
                (Loc.T("HousingTracker.ViewList"), plugin.Configuration.HousingListView, () => SetListView(true)),
            };

            foreach (var (label, items) in new[] { (Loc.T("HousingTracker.SizeFilterLabel"), sizeItems), (Loc.T("HousingTracker.AvailableTo"), ownerItems), (Loc.T("HousingTracker.LotteryLabel"), cycleItems), (Loc.T("HousingTracker.ViewLabel"), viewItems) })
            {
                Place(SegmentWidth(items));
                var (right, bottom) = SegmentGroup(new Vector2(x, rowY), label, items);
                x = right + groupGap;
                rowBottom = MathF.Max(rowBottom, bottom);
            }

            var sortWidth = 170f * S;
            Place(sortWidth);
            ImGui.SetCursorScreenPos(new Vector2(x, rowY));
            SmallCaps(Loc.T("HousingTracker.SortLabel"));
            ImGui.SetCursorScreenPos(new Vector2(x, ImGui.GetCursorScreenPos().Y));
            ImGui.SetNextItemWidth(sortWidth);
            var sortLabels = new[] { Loc.T("HousingTracker.SortLocation"), Loc.T("HousingTracker.SortPriceUp"), Loc.T("HousingTracker.SortPriceDown"), Loc.T("HousingTracker.SortTickets"), Loc.T("HousingTracker.SortSize") };
            var sort = F.Sort;
            if (ImGui.Combo("##housingSort", ref sort, sortLabels, sortLabels.Length))
            {
                F.Sort = sort;
            }
            rowBottom = MathF.Max(rowBottom, ImGui.GetItemRectMax().Y);

            var footerY = rowBottom + 14f * S;
            var countText = Loc.T("HousingTracker.ShownCount", shown, plots.Count);
            var clear = Loc.T("HousingTracker.Clear");
            var clearWidth = ImGui.CalcTextSize(clear).X + ImGui.GetStyle().FramePadding.X * 2f;
            var countWidth = ImGui.CalcTextSize(countText).X;
            var rightBlock = clearWidth + countWidth + 12f * S;
            ImGui.SetCursorScreenPos(new Vector2(origin.X, footerY));
            DrawPresets(origin.X + width - rightBlock - 20f * S);
            ImGui.SetCursorScreenPos(new Vector2(origin.X + width - rightBlock, footerY));
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(countText);
            ImGui.SameLine(0, 12f * S);
            using (ImRaii.Disabled(!HasFilters()))
            {
                if (ImGui.Button(clear))
                {
                    ClearFilters();
                }
            }
        });
    }

    private void SetListView(bool list)
    {
        plugin.Configuration.HousingListView = list;
        plugin.SaveConfiguration();
    }

    private void DrawPresets(float maxX)
    {
        var presets = plugin.Configuration.HousingFilterPresets;
        ImGui.AlignTextToFramePadding();
        ImGui.TextDisabled(Loc.T("HousingTracker.Presets").ToUpperInvariant());
        var current = F.Signature();
        var removeIndex = -1;
        for (var i = 0; i < presets.Count; i++)
        {
            ImGui.SameLine(0, 6f * S);
            if (ImGui.GetCursorScreenPos().X + ImGui.CalcTextSize(presets[i].Name).X + 30f * S > maxX)
            {
                ImGui.NewLine();
            }

            var active = presets[i].Signature() == current;
            var accent = UiKit.Accent;
            using (ImRaii.PushColor(ImGuiCol.Button, active ? accent with { W = 0.45f } : accent with { W = 0.1f }))
            using (ImRaii.PushColor(ImGuiCol.ButtonHovered, accent with { W = 0.3f }))
            using (ImRaii.PushStyle(ImGuiStyleVar.FrameRounding, 12f * S))
            {
                if (ImGui.Button(presets[i].Name + "##preset" + i))
                {
                    var keep = presets[i].Copy(string.Empty);
                    plugin.Configuration.HousingFilter = keep;
                    plugin.SaveConfiguration();
                }
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(Loc.T("HousingTracker.PresetTooltip"));
            }

            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                removeIndex = i;
            }
        }

        if (removeIndex >= 0)
        {
            presets.RemoveAt(removeIndex);
            plugin.SaveConfiguration();
        }

        ImGui.SameLine(0, 6f * S);
        if (ImGuiComponents.IconButton(FontAwesomeIcon.Plus))
        {
            presetName = string.Empty;
            ImGui.OpenPopup("##savePreset");
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(Loc.T("HousingTracker.SavePreset"));
        }

        using var popup = ImRaii.Popup("##savePreset");
        if (popup)
        {
            ImGui.TextUnformatted(Loc.T("HousingTracker.SavePreset"));
            ImGui.SetNextItemWidth(200f * S);
            if (ImGui.IsWindowAppearing())
            {
                ImGui.SetKeyboardFocusHere();
            }

            var enter = ImGui.InputTextWithHint("##presetName", Loc.T("HousingTracker.PresetNameHint"), ref presetName, 40, ImGuiInputTextFlags.EnterReturnsTrue);
            using (ImRaii.Disabled(string.IsNullOrWhiteSpace(presetName)))
            {
                if ((ImGui.Button(Loc.T("HousingTracker.Save")) || enter) && !string.IsNullOrWhiteSpace(presetName))
                {
                    presets.RemoveAll(p => string.Equals(p.Name, presetName.Trim(), StringComparison.OrdinalIgnoreCase));
                    presets.Add(F.Copy(presetName.Trim()));
                    plugin.SaveConfiguration();
                    ImGui.CloseCurrentPopup();
                }
            }
        }
    }

    private static float SegmentWidth((string Label, bool Active, Action OnClick)[] items)
    {
        var padding = 12f * S;
        return items.Sum(i => ImGui.CalcTextSize(i.Label).X + padding * 2f) + 6f * S;
    }

    private static (float Right, float Bottom) SegmentGroup(Vector2 at, string label, (string Label, bool Active, Action OnClick)[] items)
    {
        ImGui.SetCursorScreenPos(at);
        SmallCaps(label);
        var y = ImGui.GetCursorScreenPos().Y;
        var drawList = ImGui.GetWindowDrawList();
        var padding = new Vector2(12f, 5f) * S;
        var height = ImGui.GetTextLineHeight() + padding.Y * 2f;
        var widths = items.Select(i => ImGui.CalcTextSize(i.Label).X + padding.X * 2f).ToArray();
        var total = widths.Sum() + 6f * S;
        var box = new Vector2(at.X, y);
        var boxMax = box + new Vector2(total, height + 6f * S);
        drawList.AddRectFilled(box, boxMax, ImGui.GetColorU32(new Vector4(0f, 0f, 0f, 0.25f)), 8f * S);
        drawList.AddRect(box, boxMax, ImGui.GetColorU32(CardBorder), 8f * S);
        var x = box.X + 3f * S;
        for (var i = 0; i < items.Length; i++)
        {
            var item = items[i];
            var min = new Vector2(x, box.Y + 3f * S);
            ImGui.SetCursorScreenPos(min);
            if (ImGui.InvisibleButton("##seg" + label + i, new Vector2(widths[i], height)))
            {
                item.OnClick();
            }

            var hovered = ImGui.IsItemHovered();
            if (item.Active || hovered)
            {
                drawList.AddRectFilled(min, min + new Vector2(widths[i], height), ImGui.GetColorU32(item.Active ? UiKit.Accent with { W = 0.35f } : new Vector4(1f, 1f, 1f, 0.06f)), 6f * S);
            }

            drawList.AddText(min + padding, ImGui.GetColorU32(item.Active ? ImGuiCol.Text : ImGuiCol.TextDisabled), item.Label);
            x += widths[i];
        }

        ImGui.SetCursorScreenPos(new Vector2(at.X, boxMax.Y));
        ImGui.Dummy(Vector2.Zero);
        return (boxMax.X, boxMax.Y);
    }

    private static float DistrictChipWidth(string district, int count)
    {
        return 24f * S + 8f * S + 8f * S + 8f * S + ImGui.CalcTextSize(district).X + ImGui.CalcTextSize(count.ToString()).X;
    }

    private static bool DistrictChip(string district, int count, bool active)
    {
        var color = DistrictColor(district);
        var countText = count.ToString();
        var padding = new Vector2(12f, 5f) * S;
        var dot = 4f * S;
        var labelSize = ImGui.CalcTextSize(district);
        var countSize = ImGui.CalcTextSize(countText);
        var size = new Vector2(padding.X * 2f + dot * 2f + 8f * S + labelSize.X + 8f * S + countSize.X, labelSize.Y + padding.Y * 2f);
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton("##district" + district, size);
        var hovered = ImGui.IsItemHovered();
        var drawList = ImGui.GetWindowDrawList();
        var rounding = size.Y / 2f;
        drawList.AddRectFilled(pos, pos + size, ImGui.GetColorU32(color with { W = active ? 0.3f : hovered ? 0.14f : 0.06f }), rounding);
        drawList.AddRect(pos, pos + size, ImGui.GetColorU32(color with { W = active ? 0.9f : 0.35f }), rounding, ImDrawFlags.None, active ? 1.5f : 1f);
        drawList.AddCircleFilled(pos + new Vector2(padding.X + dot, size.Y / 2f), dot, ImGui.GetColorU32(color));
        var textX = pos.X + padding.X + dot * 2f + 8f * S;
        drawList.AddText(new Vector2(textX, pos.Y + padding.Y), ImGui.GetColorU32(ImGuiCol.Text), district);
        drawList.AddText(new Vector2(textX + labelSize.X + 8f * S, pos.Y + padding.Y), ImGui.GetColorU32(UiKit.Muted), countText);
        return clicked;
    }

    private static void Pill(string text, Vector4 color)
    {
        var drawList = ImGui.GetWindowDrawList();
        var padding = new Vector2(10f, 3f) * S;
        var dot = 3f * S;
        var size = ImGui.CalcTextSize(text);
        var pos = ImGui.GetCursorScreenPos();
        var full = new Vector2(padding.X * 2f + dot * 2f + 6f * S + size.X, size.Y + padding.Y * 2f);
        drawList.AddRectFilled(pos, pos + full, ImGui.GetColorU32(color with { W = 0.12f }), full.Y / 2f);
        drawList.AddRect(pos, pos + full, ImGui.GetColorU32(color with { W = 0.4f }), full.Y / 2f);
        drawList.AddCircleFilled(pos + new Vector2(padding.X + dot, full.Y / 2f), dot, ImGui.GetColorU32(color));
        drawList.AddText(pos + new Vector2(padding.X + dot * 2f + 6f * S, padding.Y), ImGui.GetColorU32(color), text);
        ImGui.Dummy(full);
    }

    private void DrawGrid(List<HousingPlotRow> plots)
    {
        var spacing = 12f * S;
        var minWidth = (plugin.Lifestream.Available ? 300f : 250f) * S;
        var avail = ImGui.GetContentRegionAvail().X;
        var columns = Math.Max(1, (int)((avail + spacing) / (minWidth + spacing)));
        var cardWidth = (avail - spacing * (columns - 1)) / columns;
        var line = ImGui.GetTextLineHeight();
        float nav;
        using (plugin.NavFont?.Push())
        {
            nav = ImGui.GetTextLineHeight();
        }

        float heading;
        using (plugin.HeadingFont?.Push())
        {
            heading = ImGui.GetTextLineHeight();
        }

        var bandHeight = heading + 34f * S;
        var cardHeight = bandHeight + 10f * S + line + 2f * S + nav + 10f * S + line + 2f * S + line + 12f * S + 8f * S + line + 12f * S;

        for (var i = 0; i < plots.Count; i++)
        {
            if (i % columns != 0)
            {
                ImGui.SameLine(0, spacing);
            }
            else if (i > 0)
            {
                ImGui.Dummy(new Vector2(0, MathF.Max(0f, spacing - ImGui.GetStyle().ItemSpacing.Y * 2f)));
            }

            DrawPlotCard(plots[i], new Vector2(cardWidth, cardHeight), bandHeight);
        }
    }

    private void DrawPlotCard(HousingPlotRow plot, Vector2 size, float bandHeight)
    {
        var key = $"{plot.DistrictName}-{plot.WardNumber}-{plot.PlotNumber}";
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton("##plot" + key, size);
        var hovered = ImGui.IsItemHovered();
        var mapRect = MapButtonRect(pos, size, bandHeight);
        var canMap = plugin.PlotLocator.CanLocate(plot.DistrictName, plot.PlotNumber);
        var mapHovered = canMap && hovered && ImGui.IsMouseHoveringRect(mapRect.Min, mapRect.Max);
        var entered = result != null && plugin.Lottery.IsEntered(result.WorldName, plot.DistrictName, plot.WardNumber, plot.PlotNumber);
        var ticketRect = (Min: pos + new Vector2(10f * S, 8f * S), Max: pos + new Vector2(10f * S, 8f * S) + TicketSize(entered));
        var ticketHovered = hovered && ImGui.IsMouseHoveringRect(ticketRect.Min, ticketRect.Max);
        var canTravel = result != null && plugin.Lifestream.Available;
        var travelRect = TravelButtonRect(canMap ? mapRect.Min.X - 6f * S : mapRect.Max.X, mapRect.Min.Y, mapRect.Max.Y);
        var travelHovered = canTravel && hovered && ImGui.IsMouseHoveringRect(travelRect.Min, travelRect.Max);
        if (clicked && ticketHovered && result != null)
        {
            plugin.Lottery.Toggle(result.WorldName, plot.DistrictName, plot.WardNumber, plot.PlotNumber, plot.Price, plot.LottoPhase == LotteryPhase.EntryOpen ? plot.LottoPhaseUntil : null);
        }
        else if (clicked)
        {
            if (travelHovered)
            {
                Travel(plot);
            }
            else if (mapHovered)
            {
                plugin.PlotLocator.Open(plot.DistrictName, plot.PlotNumber);
            }
            else
            {
                ImGui.SetClipboardText($"{plot.DistrictName} {Loc.T("HousingTracker.ColumnWard")} {plot.WardNumber + 1}, {Loc.T("HousingTracker.ColumnPlot")} {plot.PlotNumber + 1}");
                copiedKey = key;
                copiedAt = Environment.TickCount64;
            }
        }

        var drawList = ImGui.GetWindowDrawList();
        var district = DistrictColor(plot.DistrictName);
        var max = pos + size;
        var rounding = 10f * S;
        var pad = 14f * S;
        var line = ImGui.GetTextLineHeight();
        var white = ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 1f));

        drawList.AddRectFilled(pos, max, ImGui.GetColorU32(new Vector4(1f, 1f, 1f, hovered ? 0.06f : 0.035f)), rounding);
        drawList.PushClipRect(pos, max, true);

        var bandMax = new Vector2(max.X, pos.Y + bandHeight);
        drawList.AddRectFilled(pos, bandMax, ImGui.GetColorU32(district with { W = 0.18f }), rounding, ImDrawFlags.RoundCornersTop);
        drawList.AddRectFilledMultiColor(pos, bandMax, ImGui.GetColorU32(district with { W = 0.45f }), ImGui.GetColorU32(district with { W = 0.1f }), ImGui.GetColorU32(district with { W = 0f }), ImGui.GetColorU32(district with { W = 0.3f }));

        var icon = DistrictIcon(plot.DistrictName).ToIconString();
        var iconScale = 2.6f;
        Vector2 iconSize;
        float iconFontSize;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            iconSize = ImGui.CalcTextSize(icon) * iconScale;
            iconFontSize = ImGui.GetFontSize() * iconScale;
        }

        drawList.AddText(UiBuilder.IconFont, iconFontSize, new Vector2(max.X - iconSize.X - 12f * S, pos.Y + 6f * S), ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 0.1f)), icon);

        var badge = SizeLabel(plot.Size).ToUpperInvariant();
        var badgeSize = ImGui.CalcTextSize(badge);
        var badgePos = new Vector2(max.X - pad - badgeSize.X, pos.Y + bandHeight - badgeSize.Y - 10f * S);
        drawList.AddRectFilled(badgePos - new Vector2(8f, 3f) * S, badgePos + badgeSize + new Vector2(8f, 3f) * S, ImGui.GetColorU32(new Vector4(0f, 0f, 0f, 0.65f)), 10f * S);
        drawList.AddText(badgePos, white, badge);

        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var iconX = badgePos.X - 14f * S;
            foreach (var ownerIcon in OwnerIcons(plot))
            {
                var text = ownerIcon.ToIconString();
                var ownerSize = ImGui.CalcTextSize(text);
                iconX -= ownerSize.X;
                drawList.AddText(new Vector2(iconX, badgePos.Y + (badgeSize.Y - ownerSize.Y) / 2f), ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 0.8f)), text);
                iconX -= 8f * S;
            }
        }

        using (plugin.HeadingFont?.Push())
        {
            var height = ImGui.GetTextLineHeight();
            var y = pos.Y + bandHeight - height - 6f * S;
            var dot = 4f * S;
            drawList.AddCircleFilled(new Vector2(pos.X + pad + dot, y + height / 2f), dot, ImGui.GetColorU32(district));
            var nameX = pos.X + pad + dot * 2f + 8f * S;
            drawList.AddText(new Vector2(nameX + 1f, y + 1f), ImGui.GetColorU32(new Vector4(0f, 0f, 0f, 0.6f)), plot.DistrictName);
            drawList.AddText(new Vector2(nameX, y), white, plot.DistrictName);
        }

        var x = pos.X + pad;
        var right = max.X - pad;
        var cy = bandMax.Y + 10f * S;
        drawList.AddText(new Vector2(x, cy), ImGui.GetColorU32(UiKit.Muted), Loc.T("HousingTracker.LocationLabel").ToUpperInvariant());
        cy += line + 2f * S;
        using (plugin.NavFont?.Push())
        {
            drawList.AddText(new Vector2(x, cy), ImGui.GetColorU32(ImGuiCol.Text), $"{Loc.T("HousingTracker.WardShort")} {plot.WardNumber + 1}  ·  {Loc.T("HousingTracker.PlotShort")} {plot.PlotNumber + 1}");
            cy += ImGui.GetTextLineHeight() + 10f * S;
        }

        if (canMap)
        {
            var mapColor = mapHovered ? UiKit.Accent : UiKit.Accent with { W = 0.7f };
            drawList.AddRectFilled(mapRect.Min, mapRect.Max, ImGui.GetColorU32(UiKit.Accent with { W = mapHovered ? 0.3f : 0.1f }), 6f * S);
            drawList.AddRect(mapRect.Min, mapRect.Max, ImGui.GetColorU32(UiKit.Accent with { W = mapHovered ? 0.9f : 0.4f }), 6f * S);
            var mapLabel = Loc.T("HousingTracker.Map");
            string pin;
            Vector2 pinSize;
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                pin = FontAwesomeIcon.MapMarkerAlt.ToIconString();
                pinSize = ImGui.CalcTextSize(pin);
                drawList.AddText(new Vector2(mapRect.Min.X + 8f * S, mapRect.Min.Y + (mapRect.Max.Y - mapRect.Min.Y - pinSize.Y) / 2f), ImGui.GetColorU32(mapColor), pin);
            }

            var labelSize = ImGui.CalcTextSize(mapLabel);
            drawList.AddText(new Vector2(mapRect.Min.X + 8f * S + pinSize.X + 6f * S, mapRect.Min.Y + (mapRect.Max.Y - mapRect.Min.Y - labelSize.Y) / 2f), ImGui.GetColorU32(ImGuiCol.Text), mapLabel);
        }

        if (canTravel)
        {
            DrawPillButton(drawList, travelRect, FontAwesomeIcon.Route, Loc.T("HousingTracker.Travel"), travelHovered, EntryColor);
        }

        drawList.AddText(new Vector2(x, cy), ImGui.GetColorU32(UiKit.Muted), Loc.T("HousingTracker.InterestLabel").ToUpperInvariant());
        var priceLabel = Loc.T("HousingTracker.ColumnPrice").ToUpperInvariant();
        drawList.AddText(new Vector2(right - ImGui.CalcTextSize(priceLabel).X, cy), ImGui.GetColorU32(UiKit.Muted), priceLabel);
        cy += line + 2f * S;
        var price = FormatPrice(plot.Price);
        var priceWidth = ImGui.CalcTextSize(price).X;
        drawList.AddText(new Vector2(right - priceWidth, cy), ImGui.GetColorU32(UiKit.Glow), price);
        var (interest, interestColor) = Interest(plot);
        drawList.PushClipRect(new Vector2(x, cy), new Vector2(right - priceWidth - 10f * S, cy + line), true);
        drawList.AddText(new Vector2(x, cy), ImGui.GetColorU32(interestColor), interest);
        drawList.PopClipRect();

        var footerY = max.Y - line - 12f * S;
        drawList.AddLine(new Vector2(pos.X, footerY - 8f * S), new Vector2(max.X, footerY - 8f * S), ImGui.GetColorU32(CardBorder));
        var (cycle, cycleColor) = Cycle(plot);
        drawList.AddCircleFilled(new Vector2(x + 3f * S, footerY + line / 2f), 3f * S, ImGui.GetColorU32(cycleColor));
        drawList.AddText(new Vector2(x + 12f * S, footerY), ImGui.GetColorU32(cycleColor), cycle);

        var copied = copiedKey == key && Environment.TickCount64 - copiedAt < 1500;
        var stamp = copied
            ? Loc.T("HousingTracker.Copied")
            : lastUpdated is { } updated ? Loc.T("HousingTracker.ScannedAgo", Ago(DateTime.Now - updated)) : string.Empty;
        var stampSize = ImGui.CalcTextSize(stamp);
        if (x + 12f * S + ImGui.CalcTextSize(cycle).X + 12f * S + stampSize.X <= right)
        {
            drawList.AddText(new Vector2(right - stampSize.X, footerY), ImGui.GetColorU32(copied ? UiKit.Good : UiKit.Muted), stamp);
        }

        if (entered || hovered)
        {
            DrawTicket(drawList, ticketRect.Min, entered, ticketHovered);
        }

        drawList.PopClipRect();
        drawList.AddRect(pos, max, ImGui.GetColorU32(entered ? UiKit.Warn with { W = 0.9f } : hovered ? district with { W = 0.6f } : CardBorder), rounding, ImDrawFlags.None, entered ? 2f : 1f);
        drawList.AddRectFilled(pos, new Vector2(pos.X + 3f * S, max.Y), ImGui.GetColorU32(district), rounding, ImDrawFlags.RoundCornersLeft);

        if (ticketHovered)
        {
            ImGui.SetTooltip(entered ? Loc.T("HousingEntries.UnmarkTooltip") : Loc.T("HousingEntries.MarkTooltip"));
        }
        else if (travelHovered)
        {
            ImGui.SetTooltip(plugin.Lifestream.Busy ? Loc.T("HousingTracker.TravelBusy") : Loc.T("HousingTracker.TravelTooltip"));
        }
        else if (mapHovered)
        {
            ImGui.SetTooltip(Loc.T("HousingTracker.MapTooltip"));
        }
        else if (hovered)
        {
            var tip = $"{plot.DistrictName}, {Loc.T("HousingTracker.ColumnWard")} {plot.WardNumber + 1}, {Loc.T("HousingTracker.ColumnPlot")} {plot.PlotNumber + 1}\n{plot.Price:N0} Gil  ·  {OwnerLabel(plot)}";
            if (plot.LottoPhaseUntil is { } end)
            {
                tip += "\n" + Loc.T("HousingTracker.PhaseUntil", end.LocalDateTime.ToString("g", Loc.Culture));
            }

            ImGui.SetTooltip(tip + "\n\n" + Loc.T("HousingTracker.ClickToCopy"));
        }
    }

    private static Vector2 TicketSize(bool entered)
    {
        float iconWidth;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            iconWidth = ImGui.CalcTextSize(FontAwesomeIcon.Ticket.ToIconString()).X;
        }

        var text = entered ? ImGui.CalcTextSize(Loc.T("HousingEntries.MyTicket")).X + 6f * S : 0f;
        return new Vector2(iconWidth + text + 16f * S, ImGui.GetTextLineHeight() + 6f * S);
    }

    private static void DrawTicket(ImDrawListPtr drawList, Vector2 at, bool entered, bool hovered)
    {
        var size = TicketSize(entered);
        var color = UiKit.Warn;
        drawList.AddRectFilled(at, at + size, ImGui.GetColorU32(entered ? color with { W = hovered ? 0.95f : 0.85f } : new Vector4(0f, 0f, 0f, hovered ? 0.7f : 0.45f)), size.Y / 2f);
        var ink = entered ? ImGui.GetColorU32(new Vector4(0.1f, 0.07f, 0.02f, 1f)) : ImGui.GetColorU32(color with { W = hovered ? 1f : 0.7f });
        float iconWidth;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var icon = FontAwesomeIcon.Ticket.ToIconString();
            var iconSize = ImGui.CalcTextSize(icon);
            iconWidth = iconSize.X;
            drawList.AddText(at + new Vector2(8f * S, (size.Y - iconSize.Y) / 2f), ink, icon);
        }

        if (entered)
        {
            drawList.AddText(at + new Vector2(8f * S + iconWidth + 6f * S, 3f * S), ink, Loc.T("HousingEntries.MyTicket"));
        }
    }

    private void Travel(HousingPlotRow plot)
    {
        if (result == null || plugin.Lifestream.Busy)
        {
            return;
        }

        if (!plugin.Lifestream.GoToPlot(result.WorldName, plot.DistrictName, plot.WardNumber + 1, plot.PlotNumber + 1))
        {
            statusMessage = Loc.T("HousingTracker.TravelFailed");
            statusIsError = true;
        }
    }

    private static (Vector2 Min, Vector2 Max) TravelButtonRect(float right, float top, float bottom)
    {
        float iconWidth;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            iconWidth = ImGui.CalcTextSize(FontAwesomeIcon.Route.ToIconString()).X;
        }

        var width = 8f * S + iconWidth + 6f * S + ImGui.CalcTextSize(Loc.T("HousingTracker.Travel")).X + 10f * S;
        return (new Vector2(right - width, top), new Vector2(right, bottom));
    }

    private static void DrawPillButton(ImDrawListPtr drawList, (Vector2 Min, Vector2 Max) rect, FontAwesomeIcon icon, string label, bool hovered, Vector4 color)
    {
        drawList.AddRectFilled(rect.Min, rect.Max, ImGui.GetColorU32(color with { W = hovered ? 0.3f : 0.1f }), 6f * S);
        drawList.AddRect(rect.Min, rect.Max, ImGui.GetColorU32(color with { W = hovered ? 0.9f : 0.4f }), 6f * S);
        Vector2 iconSize;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var text = icon.ToIconString();
            iconSize = ImGui.CalcTextSize(text);
            drawList.AddText(new Vector2(rect.Min.X + 8f * S, rect.Min.Y + (rect.Max.Y - rect.Min.Y - iconSize.Y) / 2f), ImGui.GetColorU32(color with { W = hovered ? 1f : 0.75f }), text);
        }

        var labelSize = ImGui.CalcTextSize(label);
        drawList.AddText(new Vector2(rect.Min.X + 8f * S + iconSize.X + 6f * S, rect.Min.Y + (rect.Max.Y - rect.Min.Y - labelSize.Y) / 2f), ImGui.GetColorU32(ImGuiCol.Text), label);
    }

    private static (Vector2 Min, Vector2 Max) MapButtonRect(Vector2 pos, Vector2 size, float bandHeight)
    {
        var line = ImGui.GetTextLineHeight();
        float iconWidth;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            iconWidth = ImGui.CalcTextSize(FontAwesomeIcon.MapMarkerAlt.ToIconString()).X;
        }

        var width = 8f * S + iconWidth + 6f * S + ImGui.CalcTextSize(Loc.T("HousingTracker.Map")).X + 10f * S;
        var height = line + 10f * S;
        var max = new Vector2(pos.X + size.X - 14f * S, pos.Y + bandHeight + 10f * S + line + 2f * S + height - 4f * S);
        return (new Vector2(max.X - width, max.Y - height), max);
    }

    private static (string Text, Vector4 Color) Interest(HousingPlotRow plot)
    {
        var text = ImGui.GetStyle().Colors[(int)ImGuiCol.Text];
        var entries = plot.LottoEntries ?? 0;
        switch (plot.LottoPhase)
        {
            case LotteryPhase.EntryOpen:
                var label = Loc.T("HousingTracker.TicketsShort", entries, entries + 1);
                return entries switch
                {
                    0 => (label, EntryColor),
                    < 10 => (label, text),
                    < 30 => (label, UiKit.Warn),
                    _ => (label, UiKit.Bad),
                };
            case LotteryPhase.Results when entries > 0:
                return (Loc.T("HousingTracker.Tickets", entries), ResultsColor);
            default:
                return ("-", UiKit.Muted);
        }
    }

    private static (string Text, Vector4 Color) Cycle(HousingPlotRow plot)
    {
        return plot.LottoPhase switch
        {
            LotteryPhase.EntryOpen => (Loc.T("HousingTracker.ThisCycle"), EntryColor),
            LotteryPhase.Results => (Loc.T("HousingTracker.InResults"), ResultsColor),
            _ => (Loc.T("HousingTracker.NextCycle"), ResultsColor),
        };
    }

    private List<HousingPlotRow> Filter(List<HousingPlotRow> plots)
    {
        IEnumerable<HousingPlotRow> query = plots
            .Where(p => districts.Count == 0 || districts.Contains(p.DistrictName))
            .Where(p => sizes.Count == 0 || sizes.Contains(p.Size))
            .Where(p => (!ownerFc && !ownerPrivate)
                || (ownerFc && p.PurchaseSystem.HasFlag(PurchaseSystem.FreeCompany))
                || (ownerPrivate && p.PurchaseSystem.HasFlag(PurchaseSystem.Individual)))
            .Where(p => cycleFilter switch
            {
                1 => p.LottoPhase == LotteryPhase.EntryOpen,
                2 => p.LottoPhase != LotteryPhase.EntryOpen,
                _ => true,
            });

        query = F.Sort switch
        {
            1 => query.OrderBy(p => p.Price),
            2 => query.OrderByDescending(p => p.Price),
            3 => query.OrderBy(p => p.LottoEntries ?? 0),
            4 => query.OrderByDescending(p => p.Size).ThenBy(p => p.Price),
            _ => query.OrderBy(p => DistrictOrder(p.DistrictName)).ThenBy(p => p.WardNumber).ThenBy(p => p.PlotNumber),
        };

        return query.ToList();
    }

    private bool HasFilters() => districts.Count > 0 || sizes.Count > 0 || ownerFc || ownerPrivate || cycleFilter != 0;

    private void ClearFilters()
    {
        districts.Clear();
        sizes.Clear();
        ownerFc = false;
        ownerPrivate = false;
        cycleFilter = 0;
    }

    private static void Toggle<T>(ICollection<T> set, T value)
    {
        if (!set.Remove(value))
        {
            set.Add(value);
        }
    }

    private static int DistrictOrder(string name)
    {
        if (name.Contains("Mist", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        if (name.Contains("Lavender", StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        if (name.Contains("Goblet", StringComparison.OrdinalIgnoreCase))
        {
            return 2;
        }

        if (name.Contains("Shirogane", StringComparison.OrdinalIgnoreCase))
        {
            return 3;
        }

        return name.Contains("Empyreum", StringComparison.OrdinalIgnoreCase) ? 4 : 5;
    }

    private static Vector4 DistrictColor(string name) => DistrictOrder(name) switch
    {
        0 => new Vector4(0.3f, 0.6f, 0.95f, 1f),
        1 => new Vector4(0.45f, 0.8f, 0.4f, 1f),
        2 => new Vector4(0.95f, 0.65f, 0.3f, 1f),
        3 => new Vector4(0.95f, 0.4f, 0.5f, 1f),
        4 => new Vector4(0.72f, 0.8f, 0.95f, 1f),
        _ => NeutralColor,
    };

    private static FontAwesomeIcon DistrictIcon(string name) => DistrictOrder(name) switch
    {
        0 => FontAwesomeIcon.Anchor,
        1 => FontAwesomeIcon.Leaf,
        2 => FontAwesomeIcon.Sun,
        3 => FontAwesomeIcon.ToriiGate,
        4 => FontAwesomeIcon.Snowflake,
        _ => FontAwesomeIcon.Home,
    };

    private static List<FontAwesomeIcon> OwnerIcons(HousingPlotRow plot)
    {
        var icons = new List<FontAwesomeIcon>(2);
        if (plot.PurchaseSystem.HasFlag(PurchaseSystem.FreeCompany))
        {
            icons.Add(FontAwesomeIcon.Users);
        }

        if (plot.PurchaseSystem.HasFlag(PurchaseSystem.Individual))
        {
            icons.Add(FontAwesomeIcon.User);
        }

        return icons;
    }

    private static string OwnerLabel(HousingPlotRow plot)
    {
        var fc = plot.PurchaseSystem.HasFlag(PurchaseSystem.FreeCompany);
        var individual = plot.PurchaseSystem.HasFlag(PurchaseSystem.Individual);
        return fc && individual ? Loc.T("HousingTracker.OwnerBoth") : fc ? Loc.T("HousingTracker.OwnerFc") : Loc.T("HousingTracker.OwnerPrivate");
    }

    private static string SizeLabel(HouseSize size) => size switch
    {
        HouseSize.Small => Loc.T("HousingTracker.Size.Small"),
        HouseSize.Medium => Loc.T("HousingTracker.Size.Medium"),
        _ => Loc.T("HousingTracker.Size.Large"),
    };

    private static string FormatPrice(long price) => price >= 1_000_000
        ? (price / 1_000_000d).ToString("0.##", Loc.Culture) + " " + Loc.T("HousingTracker.Million")
        : price.ToString("N0", Loc.Culture);

    private static string Ago(TimeSpan span)
    {
        if (span.TotalMinutes < 1)
        {
            return Loc.T("HousingTracker.JustNow");
        }

        if (span.TotalHours < 1)
        {
            return $"{(int)span.TotalMinutes} min";
        }

        if (span.TotalDays < 1)
        {
            return $"{(int)span.TotalHours} h {span.Minutes} min";
        }

        return $"{(int)span.TotalDays} {Loc.T("HousingTracker.UnitDay")} {span.Hours} h";
    }

    private void StartFetch()
    {
        var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        pendingCts = cts;
        pendingTask = service.FetchAsync(cts.Token);
        statusMessage = null;
    }

    private void PollPendingTask()
    {
        if (pendingTask is not { IsCompleted: true })
        {
            return;
        }

        var task = pendingTask;
        pendingTask = null;
        pendingCts?.Dispose();
        pendingCts = null;

        if (task.IsFaulted)
        {
            statusMessage = Loc.T("HousingTracker.Error.FetchFailed");
            statusIsError = true;
            return;
        }

        if (task.IsCanceled)
        {
            statusMessage = Loc.T("HousingTracker.Error.TimedOut");
            statusIsError = true;
            return;
        }

        if (task.Result == null)
        {
            statusMessage = Loc.T("HousingTracker.Error.NoHomeWorld");
            statusIsError = true;
            return;
        }

        result = task.Result;
        lastUpdated = DateTime.Now;
        statusMessage = null;
    }
}
