using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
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
    internal static string? NewIssueUrl => Configured ? $"https://github.com/{Repository}/issues/new" : null;

    internal sealed record Release(Version Version, long Size, string Notes, bool ViaLocalXray = false);
    private const int LocalXrayPort = 18790;
    internal const long MaxBytes = 250 * 1024 * 1024;
    internal const string PublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEcypW1n4iWDyVrilWsqfrBJ+E5RCEGfQ80CHCUOJvK1zCSRsCTFhBMP2RVmeEaV1hDuRVHgZMmvMjcaRhBqXvhA==";

    public static async Task<Release?> CheckAsync()
    {
        if (!Configured) return null;
        var installed = Version.Parse(AppVersion.Current);
        bool[] routes = LocalXrayIsListening() ? [false, true] : [false];
        foreach (bool viaLocalXray in routes)
        {
            try
            {
                using var http = CreateClient(viaLocalXray, followRedirects: false, TimeSpan.FromSeconds(15), 1024 * 1024);
                using var response = await http.GetAsync($"https://api.github.com/repos/{Repository}/releases/latest");
                if (response.StatusCode == HttpStatusCode.NotFound) return null;
                response.EnsureSuccessStatusCode();
                var release = NewerRelease(await response.Content.ReadAsStringAsync(), installed);
                return release is null ? null : release with { ViaLocalXray = viaLocalXray };
            }
            catch (Exception ex) when (IsNetworkFailure(ex) || ex is JsonException)
            {
                ServiceDebugLog.Write("update", $"GitHub API ({RouteName(viaLocalXray)}): {ex.Message}");
            }
        }

        Exception? lastFailure = null;
        foreach (bool viaLocalXray in routes)
        {
            try
            {
                return await CheckReleasePageAsync(installed, viaLocalXray);
            }
            catch (Exception ex) when (IsNetworkFailure(ex))
            {
                lastFailure = ex;
                ServiceDebugLog.Write("update", $"Страница релизов GitHub ({RouteName(viaLocalXray)}): {ex.Message}");
            }
        }
        throw new HttpRequestException("GitHub не ответил на проверку обновлений.", lastFailure);
    }

    private static async Task<Release?> CheckReleasePageAsync(Version installed, bool viaLocalXray)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(18));
        using var page = CreateClient(viaLocalXray, followRedirects: false, TimeSpan.FromSeconds(18), 1024);
        using var response = await page.GetAsync(ReleasesUrl, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        if ((int)response.StatusCode is < 300 or >= 400)
            throw new HttpRequestException($"Неожиданный ответ GitHub HTTP {(int)response.StatusCode}.");
        var location = response.Headers.Location;
        var version = VersionFromReleaseLocation(location);
        if (version is null) throw new HttpRequestException("GitHub не вернул адрес стабильного релиза.");
        if (version <= installed) return null;

        var url = AssetUrl(version);
        using var assets = CreateClient(viaLocalXray, followRedirects: true, TimeSpan.FromSeconds(18), 1024);
        var sizes = await Task.WhenAll(AssetLengthAsync(assets, url, timeout.Token),
            AssetLengthAsync(assets, url + ".sig", timeout.Token));
        return sizes[0] is > 0 and <= MaxBytes && sizes[1] == 64
            ? new Release(version, sizes[0]!.Value, "", viaLocalXray) : null;
    }

    internal static Version? VersionFromReleaseLocation(Uri? location)
    {
        if (location is null) return null;
        var uri = new Uri(new Uri(ReleasesUrl), location);
        var prefix = $"/{Repository}/releases/tag/";
        if (uri.Scheme != Uri.UriSchemeHttps || uri.Host != "github.com" || !uri.IsDefaultPort ||
            uri.UserInfo.Length > 0 || !uri.AbsolutePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        return ParseStableTag(uri.AbsolutePath[prefix.Length..]);
    }

    private static Version? ParseStableTag(string? tag)
    {
        if (tag is null || !tag.StartsWith('v') || !Version.TryParse(tag[1..], out var version) ||
            version.Build < 0 || version.Revision >= 0 || tag != $"v{version}") return null;
        return version;
    }

    private static async Task<long?> AssetLengthAsync(HttpClient client, string url, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Head, url);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        return response.Content.Headers.ContentLength;
    }

    private static string AssetUrl(Version version) => $"https://github.com/{Repository}/releases/download/v{version}/ProFix.exe";
    private static string RouteName(bool viaLocalXray) => viaLocalXray ? "локальный Xray" : "системное подключение";

    private static bool IsNetworkFailure(Exception ex) =>
        ex is HttpRequestException or HttpIOException or OperationCanceledException;

    private static bool LocalXrayIsListening()
    {
        var processes = Process.GetProcessesByName("xraycore");
        try
        {
            return processes.Length > 0 && IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()
                .Any(ep => ep.Port == LocalXrayPort && IPAddress.IsLoopback(ep.Address));
        }
        catch (NetworkInformationException) { return false; }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }

    private static HttpClient CreateClient(bool viaLocalXray, bool followRedirects, TimeSpan timeout, long maxBuffer)
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = followRedirects,
            MaxAutomaticRedirections = 4,
            UseCookies = false
        };
        if (viaLocalXray) handler.Proxy = new WebProxy(IPAddress.Loopback.ToString(), LocalXrayPort);
        var http = new HttpClient(handler)
        {
            Timeout = timeout, MaxResponseContentBufferSize = maxBuffer
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"ProFix/{AppVersion.Current}");
        return http;
    }

    internal static Release? NewerRelease(string json, Version installed)
    {
        using var doc = JsonDocument.Parse(json);
        var release = doc.RootElement;
        if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean()) return null;
        var version = ParseStableTag(release.GetProperty("tag_name").GetString());
        if (version is null || version <= installed) return null;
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
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        var ct = timeout.Token;
        try
        {
            await DownloadUsingAsync(release, progress, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && IsNetworkFailure(ex) &&
            (release.ViaLocalXray || LocalXrayIsListening()))
        {
            ServiceDebugLog.Write("update", $"Загрузка ({RouteName(release.ViaLocalXray)}): {ex.Message}");
            await DownloadUsingAsync(release with { ViaLocalXray = !release.ViaLocalXray }, progress, ct);
        }
    }

    private static async Task DownloadUsingAsync(Release release, IProgress<int> progress, CancellationToken ct)
    {
        var url = AssetUrl(release.Version);
        using var http = CreateClient(release.ViaLocalXray, followRedirects: true, TimeSpan.FromSeconds(45), 1024);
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
