using System;
using System.Collections.Generic;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace KitC4T.Services.HousingTracker;

public sealed class PlotLocator
{
    private static readonly (string Key, uint Territory, string Name)[] Districts =
    {
        ("Mist", 339, "Mist"),
        ("Lavender", 340, "The Lavender Beds"),
        ("Goblet", 341, "The Goblet"),
        ("Shirogane", 641, "Shirogane"),
        ("Empyreum", 979, "Empyreum"),
    };

    public static string? DistrictNameFor(uint territory)
    {
        foreach (var district in Districts)
        {
            if (district.Territory == territory)
            {
                return district.Name;
            }
        }

        return null;
    }

    public int? NearestPlot(uint territory, float x, float z, float maxDistance = 25f)
    {
        markers ??= Load();
        int? best = null;
        var bestDistance = maxDistance * maxDistance;
        foreach (var ((markerTerritory, plot), marker) in markers)
        {
            if (markerTerritory != territory)
            {
                continue;
            }

            var dx = marker.X - x;
            var dz = marker.Z - z;
            var distance = dx * dx + dz * dz;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = plot;
            }
        }

        return best;
    }

    private readonly IDataManager dataManager;
    private readonly IGameGui gameGui;
    private readonly IPluginLog log;
    private Dictionary<(uint Territory, int Plot), (uint Map, float X, float Z)>? markers;

    internal PlotLocator(IDataManager dataManager, IGameGui gameGui, IPluginLog log)
    {
        this.dataManager = dataManager;
        this.gameGui = gameGui;
        this.log = log;
    }

    public bool CanLocate(string districtName, int plotNumber) => Find(districtName, plotNumber) != null;

    public bool Open(string districtName, int plotNumber)
    {
        var territory = TerritoryFor(districtName);
        if (territory == 0 || Find(districtName, plotNumber) is not { } marker)
        {
            return false;
        }

        try
        {
            var payload = new MapLinkPayload(territory, marker.Map, (int)(marker.X * 1000f), (int)(marker.Z * 1000f));
            return gameGui.OpenMapWithMapLink(payload);
        }
        catch (Exception ex)
        {
            log.Warning(ex, "[KitC4T] Karte konnte nicht geöffnet werden.");
            return false;
        }
    }

    private (uint Map, float X, float Z)? Find(string districtName, int plotNumber)
    {
        var territory = TerritoryFor(districtName);
        if (territory == 0)
        {
            return null;
        }

        markers ??= Load();
        return markers.TryGetValue((territory, plotNumber), out var marker) ? marker : null;
    }

    private Dictionary<(uint, int), (uint, float, float)> Load()
    {
        var result = new Dictionary<(uint, int), (uint, float, float)>();
        try
        {
            foreach (var row in dataManager.GetSubrowExcelSheet<HousingMapMarkerInfo>())
            {
                foreach (var plot in row)
                {
                    if (plot.Map.ValueNullable is not { } map || map.TerritoryType.RowId == 0)
                    {
                        continue;
                    }

                    result.TryAdd((map.TerritoryType.RowId, plot.SubrowId), (map.RowId, plot.X, plot.Z));
                }
            }
        }
        catch (Exception ex)
        {
            log.Warning(ex, "[KitC4T] Grundstückspositionen konnten nicht gelesen werden.");
        }

        return result;
    }

    private static uint TerritoryFor(string districtName)
    {
        foreach (var (key, territory, _) in Districts)
        {
            if (districtName.Contains(key, StringComparison.OrdinalIgnoreCase))
            {
                return territory;
            }
        }

        return 0;
    }
}
