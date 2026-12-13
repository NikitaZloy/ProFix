using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NetFix.Models;

namespace NetFix.Services;

internal sealed record AdvisorProfile(NetworkGoal Goal, string Template, string Id, bool Measured,
    string[] Domains, string FileName, string ListName, byte[] Strategy)
{
    internal string Title => $"ProFix · {Goal} · {Id}";
    private const string ListArgument = "--hostlist=\"%LISTS%list-general-user.txt\"";
    private static readonly Regex Allowed = new(@"^general(?: \([A-Za-z0-9 _+.-]{1,48}\))?\.bat\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static string[] DomainsFor(NetworkGoal goal) => goal switch
    {
        NetworkGoal.YouTube => ["youtube.com", "youtu.be", "googlevideo.com", "ytimg.com", "youtubei.googleapis.com"],
        NetworkGoal.Discord => ["discord.com", "discord.gg", "discordapp.com", "discordapp.net", "discord.media"],
        NetworkGoal.Telegram => ["telegram.org", "t.me", "telegram.me"],
        NetworkGoal.Spotify => ["spotify.com", "scdn.co", "spotifycdn.com", "pscdn.co", "audio-ak-spotify-com.akamaized.net"],
        NetworkGoal.Codex => ["chatgpt.com", "openai.com", "oaistatic.com", "oaiusercontent.com"],
        _ => []
    };

    internal static AdvisorProfile? Plan(NetworkReport report, string root, ZapretConfigCache? cache)
    {
        if (!report.CanCustomize || !Directory.Exists(root) || !Directory.Exists(Path.Combine(root, "lists"))) return null;
        var domains = DomainsFor(report.Goal);
        if (domains.Length == 0) return null;
        string current = cache?.CurrentConfig ?? "";
        bool failure = report.Services.Any(x => x.State is Reach.Offline or Reach.Timeout);
        var tested = (cache?.ValidConfigs ?? []).Concat(cache?.PartialConfigs ?? [])
            .Where(c => !c.IsFromMod && c.Tests is { Count: > 0 } && c.Name is not null && Allowed.IsMatch(c.Name))
            .Select(c => (Config: c, Hits: c.Tests.Values.Where(t => t.ServiceName?.Contains(report.Goal.ToString(), StringComparison.OrdinalIgnoreCase) == true).ToArray()))
            .Where(x => x.Hits.Length > 0 && x.Hits.All(t => t.IsSuccess))
            .OrderBy(x => failure && string.Equals(x.Config.Name, current, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(x => x.Config.IsValid).ThenByDescending(x => x.Hits.Length)
            .ThenBy(x => x.Config.ErrorCount).ThenBy(x => x.Config.PingSortKey)
            .Select(x => x.Config.Name).ToArray();
        var candidates = tested.Concat([current, "general.bat"]).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var name in candidates)
        {
            if (!Allowed.IsMatch(name) || name.StartsWith("general (ProFix ", StringComparison.OrdinalIgnoreCase)) continue;
            var file = new FileInfo(Path.Combine(root, name));
            if (!file.Exists || file.Length is <= 0 or > 524288 || (file.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            // Latin1 is a byte-for-byte pass-through. Only the fixed ASCII host-list switch is extended.
            string original = Encoding.Latin1.GetString(File.ReadAllBytes(file.FullName));
            if (!original.Contains(ListArgument, StringComparison.OrdinalIgnoreCase)) continue;
            string signature = original + "\n" + string.Join('\n', domains);
            string id = Convert.ToHexString(SHA256.HashData(Encoding.Latin1.GetBytes(signature)))[..10];
            string list = $"profix-{report.Goal}-{id}.txt";
            string updated = original.Replace(ListArgument, ListArgument + " --hostlist=\"%LISTS%" + list + "\"", StringComparison.OrdinalIgnoreCase);
            return new(report.Goal, name, id, tested.Contains(name, StringComparer.OrdinalIgnoreCase), domains, $"general (ProFix {report.Goal} {id}).bat",
                list, Encoding.Latin1.GetBytes(updated));
        }
        return null;
    }

    internal static ZapretConfigCache ReadCache(string path) => !File.Exists(path) ? new() :
        JsonSerializer.Deserialize<ZapretConfigCache>(File.ReadAllText(path)) ?? throw new InvalidDataException("Нет данных стратегий.");

    // A user action registers the strategy. Applying it still goes through the normal strategy UI.
    internal void Register(string root, string cachePath)
    {
        var cache = ReadCache(cachePath);
        if (cache.ValidConfigs == null || cache.PartialConfigs == null) throw new InvalidDataException("Повреждён список стратегий.");
        string lists = Path.Combine(root, "lists");
        if ((File.GetAttributes(lists) & FileAttributes.ReparsePoint) != 0) throw new IOException("Недоступен каталог списков.");
        var created = new List<string>();
        string tmp = cachePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        void Put(string path, byte[] bytes)
        {
            if (File.Exists(path))
            {
                var old = new FileInfo(path);
                if (old.Length != bytes.Length || (old.Attributes & FileAttributes.ReparsePoint) != 0 ||
                    !File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
                    throw new IOException("Такой файл уже изменён. Существующий профиль сохранён.");
                return;
            }
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            created.Add(path);
            stream.Write(bytes);
        }

        try
        {
            Put(Path.Combine(lists, ListName), Encoding.ASCII.GetBytes(string.Join("\r\n", Domains) + "\r\n"));
            Put(Path.Combine(root, FileName), Strategy);
            if (!cache.GetSelectableConfigs().Any(c => c.Name == FileName))
                cache.PartialConfigs.Add(new ZapretConfig { Name = FileName, CustomName = Title });
            if (!cache.FavoriteConfigs.Contains(FileName)) cache.FavoriteConfigs.Insert(0, FileName);
            Put(tmp, JsonSerializer.SerializeToUtf8Bytes(cache, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, cachePath, true);
        }
        catch
        {
            foreach (var path in created)
                try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
    }
}
