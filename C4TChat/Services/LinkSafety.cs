using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;

namespace C4TChat.Services;

internal enum LinkRisk
{
    None,
    Caution,
    Danger,
}

internal static class LinkSafety
{
    internal static bool Enabled { get; set; } = true;

    private static readonly string[] OfficialDomains =
    {
        "finalfantasyxiv.com",
        "square-enix.com",
        "square-enix-games.com",
        "square-enix.co.jp",
        "square-enix.eu",
        "playonline.com",
        "sqex.to",
        "sqex.link",
        "jp.finalfantasyxiv.com",
    };

    private static readonly string[] CommunityDomains =
    {
        "universalis.app",
        "garlandtools.org",
        "xivapi.com",
        "ffxivcollect.com",
        "ffxivteamcraft.com",
        "tomestone.gg",
        "consolegameswiki.com",
        "gamerescape.com",
        "eorzeacollection.com",
        "fflogs.com",
        "xivanalysis.com",
        "lalachievements.com",
        "xiv-housing.com",
        "ffxivhousing.com",
        "ffxiv.wiki",
        "goatcorp.github.io",
        "github.com",
        "reddit.com",
        "youtube.com",
        "youtu.be",
        "twitch.tv",
        "discord.gg",
        "discord.com",
    };

    private static readonly string[] Shorteners =
    {
        "bit.ly", "tinyurl.com", "t.co", "cutt.ly", "is.gd", "rb.gy", "shorturl.at", "goo.gl", "ow.ly", "tiny.cc", "s.id", "rebrand.ly", "t.ly", "v.gd", "shorturl.gg", "lnkd.in",
    };

    private static readonly string[] BrandTokens = { "finalfantasy", "squareenix", "mogstation", "lodestone", "playonline", "sqex" };

    private static readonly string[] BrandTargets = { "finalfantasyxiv", "squareenix", "mogstation", "playonline" };

    private static readonly string[] BaitWords = { "event", "gift", "reward", "giveaway", "free", "login", "signin", "account", "verify", "security", "support", "promo", "bonus", "fanfest", "anniversary", "mount" };

    private static readonly string[] TwoPartSuffixes = { "co.jp", "co.uk", "com.br", "com.au", "co.kr", "com.cn", "com.tr", "com.ru" };

    private static readonly Dictionary<string, (LinkRisk Risk, string Reason)> Cache = new(StringComparer.OrdinalIgnoreCase);

    internal static LinkRisk Risk(string url) => Assess(url).Risk;

    internal static (LinkRisk Risk, string Reason) Assess(string url)
    {
        if (!Enabled || string.IsNullOrEmpty(url))
        {
            return (LinkRisk.None, string.Empty);
        }

        lock (Cache)
        {
            if (Cache.TryGetValue(url, out var cached))
            {
                return cached;
            }

            var result = Evaluate(url);
            if (Cache.Count > 2000)
            {
                Cache.Clear();
            }

            Cache[url] = result;
            return result;
        }
    }

    private static (LinkRisk Risk, string Reason) Evaluate(string url)
    {
        var candidate = url.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "https://" + url : url;
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri))
        {
            return (LinkRisk.None, string.Empty);
        }

        var host = uri.Host.ToLowerInvariant().TrimEnd('.');
        if (Matches(host, OfficialDomains) || Matches(host, CommunityDomains))
        {
            return (LinkRisk.None, string.Empty);
        }

        if (host.Contains("xn--"))
        {
            return (LinkRisk.Danger, "LinkSafety.ReasonPunycode");
        }

        if (IPAddress.TryParse(host, out _))
        {
            return (LinkRisk.Danger, "LinkSafety.ReasonIp");
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            return (LinkRisk.Danger, "LinkSafety.ReasonUserInfo");
        }

        var registrable = Registrable(host);
        var label = registrable.Split('.')[0];
        var normalized = Normalize(host);
        if (BrandTokens.Any(normalized.Contains))
        {
            return (LinkRisk.Danger, "LinkSafety.ReasonImitation");
        }

        var normalizedLabel = Normalize(label);
        if (BrandTargets.Any(t => Distance(normalizedLabel, t) <= 2))
        {
            return (LinkRisk.Danger, "LinkSafety.ReasonImitation");
        }

        if (normalized.Contains("ffxiv") || normalized.Contains("ff14") || normalized.Contains("eorzea"))
        {
            var text = (normalized + " " + uri.AbsolutePath.ToLowerInvariant()).Replace("-", string.Empty);
            if (BaitWords.Any(text.Contains))
            {
                return (LinkRisk.Danger, "LinkSafety.ReasonBait");
            }
        }

        if (Matches(host, Shorteners))
        {
            return (LinkRisk.Caution, "LinkSafety.ReasonShortener");
        }

        return (LinkRisk.None, string.Empty);
    }

    private static bool Matches(string host, IEnumerable<string> domains) =>
        domains.Any(d => host == d || host.EndsWith("." + d, StringComparison.Ordinal));

    private static string Registrable(string host)
    {
        var parts = host.Split('.');
        if (parts.Length <= 2)
        {
            return host;
        }

        var lastTwo = parts[^2] + "." + parts[^1];
        return TwoPartSuffixes.Contains(lastTwo) && parts.Length >= 3
            ? parts[^3] + "." + lastTwo
            : lastTwo;
    }

    private static string Normalize(string text)
    {
        var chars = text.ToLowerInvariant().Select(c => c switch
        {
            '0' => 'o',
            '1' => 'l',
            '3' => 'e',
            '4' => 'a',
            '5' => 's',
            '7' => 't',
            _ => c,
        }).Where(c => c != '-' && c != '_');
        var result = new string(chars.ToArray());
        return result.Replace("rn", "m").Replace("vv", "w");
    }

    private static int Distance(string a, string b)
    {
        if (Math.Abs(a.Length - b.Length) > 2)
        {
            return 99;
        }

        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++)
        {
            previous[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
            }

            (previous, current) = (current, previous);
        }

        return previous[b.Length];
    }
}
