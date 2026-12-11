using System.Net.Http;
using System.IO;
using System.Security.Cryptography;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NetFix.Services;

internal static class UpdateService
{
    // Baked into the build. A local settings file cannot redirect this check.
    private static readonly string? Repository = typeof(UpdateService).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "ProFixRepository")?.Value;

    public static bool Configured => Repository is not null &&
        Regex.IsMatch(Repository, @"\A[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9][A-Za-z0-9._-]{0,99}\z");
    public static string ReleasesUrl => $"https://github.com/{Repository}/releases/latest";

    internal sealed record Release(Version Version, long Size, string Notes);
    internal const long MaxBytes = 250 * 1024 * 1024;
    internal const string PublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEcypW1n4iWDyVrilWsqfrBJ+E5RCEGfQ80CHCUOJvK1zCSRsCTFhBMP2RVmeEaV1hDuRVHgZMmvMjcaRhBqXvhA==";

    public static async Task<Release?> CheckAsync()
    {
        if (!Configured) return null;
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(12), MaxResponseContentBufferSize = 1024 * 1024
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"ProFix/{AppVersion.Current}");
        using var response = await http.GetAsync($"https://api.github.com/repos/{Repository}/releases/latest");
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync();
        return NewerRelease(json, Version.Parse(AppVersion.Current));
    }

    internal static Release? NewerRelease(string json, Version installed)
    {
        using var doc = JsonDocument.Parse(json);
        var release = doc.RootElement;
        if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean()) return null;
        var tag = release.GetProperty("tag_name").GetString()?.TrimStart('v', 'V');
        if (!Version.TryParse(tag, out var version) || version.Build < 0 || version.Revision >= 0 || version <= installed)
            return null;
        if (release.GetProperty("tag_name").GetString() != $"v{version}") return null;
        var assets = release.GetProperty("assets").EnumerateArray()
            .Where(a => a.GetProperty("state").GetString() == "uploaded")
            .ToDictionary(a => a.GetProperty("name").GetString()!, a => a.GetProperty("size").GetInt64());
        if (assets.GetValueOrDefault("ProFix.exe") is not (> 0 and <= MaxBytes) ||
            assets.GetValueOrDefault("ProFix.exe.sig") != 64) return null;
        string notes = release.TryGetProperty("body", out var b) ? b.GetString()?.Trim() ?? "" : "";
        if (notes.Length > 300) notes = notes[..297] + "…";
        return new(version, assets["ProFix.exe"], notes);
    }

    internal static void Verify(Stream file, byte[] signature)
    {
        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(PublicKey), out _);
        if (signature.Length != 64 || !key.VerifyData(file, signature, HashAlgorithmName.SHA256))
            throw new InvalidDataException("Подпись ProFix не совпала. Установка отменена.");
    }

    internal static async Task DownloadAndStartAsync(Release release, IProgress<int> progress, CancellationToken token)
    {
        if (!Configured || release.Version <= Version.Parse(AppVersion.Current) ||
            release.Size is not (> 0 and <= MaxBytes)) throw new InvalidDataException();
        var url = $"https://github.com/{Repository}/releases/download/v{release.Version}/ProFix.exe";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        var ct = timeout.Token;
        using var http = new HttpClient(new HttpClientHandler { MaxAutomaticRedirections = 4, UseCookies = false })
            { MaxResponseContentBufferSize = 1024, Timeout = TimeSpan.FromSeconds(45) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"ProFix/{AppVersion.Current}");
        byte[] sig = await http.GetByteArrayAsync(url + ".sig", ct);
        if (sig.Length != 64) throw new InvalidDataException("Неверная подпись обновления.");
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(ct);
        var stage = Path.Combine(AppContext.BaseDirectory, $"ProFix-{Guid.NewGuid():N}.next.exe");
        bool created = false;
        try
        {
            await using (var output = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            {
                created = true;
                var buffer = new byte[81920];
                int count, last = -1;
                while ((count = await input.ReadAsync(buffer, ct)) != 0)
                {
                    if (output.Position + count > release.Size) throw new InvalidDataException("Размер файла не совпал.");
                    await output.WriteAsync(buffer.AsMemory(0, count), ct);
                    int percent = (int)(100 * output.Position / release.Size);
                    if (last != percent) progress.Report(last = percent);
                }
                if (output.Position != release.Size) throw new EndOfStreamException("Загрузка прервалась.");
            }
            await Task.Run(() => ReleaseInstaller.Start(stage, sig, release.Version, ct), ct);
        }
        catch
        {
            if (created) try { File.Delete(stage); } catch { }
            throw;
        }
    }
}
