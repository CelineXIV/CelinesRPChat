using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace KitC4T.Services.ShoppingList;

internal static class ShoppingListParser
{
    private static readonly Regex MakePlaceItemLineRegex = new(@"^(.+):\s*(\d+)\s*$", RegexOptions.Compiled);
    private static readonly Regex TeamcraftItemLineRegex = new(@"^(\d+)\s*x\s+(.+)$", RegexOptions.Compiled);

    public static List<ShoppingListEntry> Parse(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');

        var makePlaceMatches = 0;
        var teamcraftMatches = 0;
        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (TeamcraftItemLineRegex.IsMatch(line))
            {
                teamcraftMatches++;
            }
            else if (MakePlaceItemLineRegex.IsMatch(line))
            {
                makePlaceMatches++;
            }
        }

        return teamcraftMatches > makePlaceMatches ? ParseTeamcraft(lines) : ParseMakePlace(lines);
    }

    public static List<ShoppingListEntry> Merge(IReadOnlyList<ShoppingListEntry> existing, IReadOnlyList<ShoppingListEntry> imported)
    {
        var quantities = new Dictionary<(string Category, string Name), int>();
        foreach (var entry in existing.Concat(imported))
        {
            var key = (entry.Category, entry.Name);
            quantities[key] = quantities.GetValueOrDefault(key) + entry.Quantity;
        }

        return quantities
            .Select(kv => new ShoppingListEntry { Category = kv.Key.Category, Name = kv.Key.Name, Quantity = kv.Value })
            .ToList();
    }

    private static List<ShoppingListEntry> ParseMakePlace(string[] lines)
    {
        var quantities = new Dictionary<(string Category, string Name), int>();
        string? pendingHeaderCandidate = null;
        string? currentCategory = null;
        var skipCategory = false;

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (line.Length >= 3 && line.All(c => c == '='))
            {
                currentCategory = pendingHeaderCandidate ?? currentCategory;
                skipCategory = currentCategory != null && currentCategory.Contains("with dye", StringComparison.OrdinalIgnoreCase);
                pendingHeaderCandidate = null;
                continue;
            }

            var match = MakePlaceItemLineRegex.Match(line);
            if (!match.Success)
            {
                pendingHeaderCandidate = line;
                continue;
            }

            pendingHeaderCandidate = null;
            if (skipCategory || currentCategory == null)
            {
                continue;
            }

            var name = match.Groups[1].Value.Trim();
            var quantity = int.Parse(match.Groups[2].Value);
            var key = (currentCategory, name);
            quantities[key] = quantities.GetValueOrDefault(key) + quantity;
        }

        return quantities
            .Select(kv => new ShoppingListEntry { Category = kv.Key.Category, Name = kv.Key.Name, Quantity = kv.Value })
            .ToList();
    }

    private static List<ShoppingListEntry> ParseTeamcraft(string[] lines)
    {
        var quantities = new Dictionary<(string Category, string Name), int>();
        var currentCategory = "Teamcraft";

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            var match = TeamcraftItemLineRegex.Match(line);
            if (!match.Success)
            {
                var header = line.TrimEnd(':', ' ').Trim();
                currentCategory = header.Length > 0 ? header : "Teamcraft";
                continue;
            }

            var quantity = int.Parse(match.Groups[1].Value);
            var name = match.Groups[2].Value.Trim();
            var key = (currentCategory, name);
            quantities[key] = quantities.GetValueOrDefault(key) + quantity;
        }

        return quantities
            .Select(kv => new ShoppingListEntry { Category = kv.Key.Category, Name = kv.Key.Name, Quantity = kv.Value })
            .ToList();
    }
}
