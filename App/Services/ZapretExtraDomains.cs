using System.IO;

namespace NetFix.Services;

public static class ZapretExtraDomains
{
    private const string Marker = "# NetFix: telegram links";
    private const string SpotifyMarker = "# ProFix: Spotify";
    private static readonly object SpotifyListLock = new();
    private static readonly string[] TelegramLinkDomains = ["t.me", "telegram.me"];

    public static void EnsureTelegramLinksForZapret2()
    {
        try
        {
            if (!ZapretPaths.IsInstalled(ZapretPaths.GenerationV2)) return;

            var path = Path.Combine(ZapretPaths.RootV2, "lists", "list-general-user.txt");
            var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : [];
            if (lines.Contains(Marker)) return;

            lines.Add(Marker);
            lines.AddRange(TelegramLinkDomains.Where(domain => !lines.Contains(domain, StringComparer.OrdinalIgnoreCase)));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllLines(path, lines);
            ServiceDebugLog.Write("lists", "Домены ссылок Telegram добавлены в список Zapret 2");
        }
        catch (Exception ex)
        {
            ServiceDebugLog.Write("lists", $"Домены Telegram не добавлены: {ex.Message}");
        }
    }

    internal static void EnsureSpotifyFor(string zapretRoot)
    {
        try
        {
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(zapretRoot));
            if (!string.Equals(root, ZapretPaths.RootV1, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(root, ZapretPaths.RootV2, StringComparison.OrdinalIgnoreCase)) return;

            lock (SpotifyListLock)
            {
                if (AppendSpotifyDomains(root))
                    ServiceDebugLog.Write("lists", "Домены Spotify добавлены в общий список Zapret");
            }
        }
        catch (Exception ex)
        {
            ServiceDebugLog.Write("lists", $"Домены Spotify не добавлены: {ex.Message}");
        }
    }

    private static bool AppendSpotifyDomains(string zapretRoot)
    {
        string directory = Path.Combine(zapretRoot, "lists");
        string path = Path.Combine(directory, "list-general-user.txt");
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (File.Exists(path))
            existing.UnionWith(File.ReadLines(path).Select(line => line.Trim()));

        using var resource = typeof(ZapretExtraDomains).Assembly
            .GetManifestResourceStream("ProFix.Spotify.zapret-domains.txt")
            ?? throw new InvalidOperationException("В сборке отсутствует список Spotify.");
        using var reader = new StreamReader(resource);
        var missing = new List<string>();
        while (reader.ReadLine() is { } line)
        {
            if (existing.Add(line)) missing.Add(line);
        }
        if (missing.Count == 0) return false;

        if (!existing.Contains(SpotifyMarker)) missing.Insert(0, SpotifyMarker);
        Directory.CreateDirectory(directory);
        string separator = Environment.NewLine;
        File.AppendAllText(path, separator + string.Join(separator, missing) + separator);
        return true;
    }
}
