using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text.Json;

namespace NetFix.Services;

internal enum YouTubeRoute { Direct, PersonalXray }

internal static class YouTubeBrowserProxy
{
    internal const int Port = 18791;
    private const int PersonalPort = 18790;
    private const string Loopback = "127.0.0.1";
    private static readonly string[] Domains =
    [
        "domain:youtube.com", "domain:youtu.be", "domain:youtube-nocookie.com",
        "domain:googlevideo.com", "domain:ytimg.com", "domain:youtubei.googleapis.com",
        "domain:youtube.googleapis.com", "full:yt3.ggpht.com"
    ];

    private static readonly (string Url, bool AcceptNotFound)[] Probes =
    [
        ("https://www.youtube.com/", false),
        ("https://i.ytimg.com/vi/aqz-KE-bpKQ/hqdefault.jpg", false),
        ("https://redirector.googlevideo.com/", true)
    ];
    private static readonly SemaphoreSlim Operation = new(1, 1);
    private static readonly object ProcessLock = new();
    private static readonly string Folder = Path.Combine(ProFixPaths.Data, "browser-youtube");
    private static Process? _process;
    private static YouTubeRoute? _route;
    private static bool _shuttingDown;

    internal static YouTubeRoute? ActiveRoute
    {
        get { lock (ProcessLock) return _process is { HasExited: false } ? _route : null; }
    }

    internal static string PrepareExtension()
    {
        var target = Path.Combine(Folder, "extension");
        Directory.CreateDirectory(target);
        foreach (var name in new[] { "manifest.json", "proxy.js" })
        {
            using var resource = typeof(YouTubeBrowserProxy).Assembly
                .GetManifestResourceStream("ProFix.YouTubeBrowser." + name)
                ?? throw new InvalidDataException($"В сборке отсутствует файл расширения {name}.");
            using var memory = new MemoryStream();
            resource.CopyTo(memory);
            var bytes = memory.ToArray();
            var path = Path.Combine(target, name);
            if (!File.Exists(path) || !bytes.AsSpan().SequenceEqual(File.ReadAllBytes(path)))
                File.WriteAllBytes(path, bytes);
        }
        return target;
    }

    internal static async Task<YouTubeRoute> StartOrCheckAsync()
    {
        await Operation.WaitAsync();
        try
        {
            if (ActiveRoute is { } current && await CheckRouteAsync(Port))
                return current;

            Stop();
            StartProcess(YouTubeRoute.Direct);
            if (await CheckRouteAsync(Port))
                return MarkReady(YouTubeRoute.Direct);

            Stop();
            if (PortIsListening(PersonalPort))
            {
                StartProcess(YouTubeRoute.PersonalXray);
                if (await CheckRouteAsync(Port))
                    return MarkReady(YouTubeRoute.PersonalXray);
                Stop();
            }

            throw new IOException("Сайт, миниатюры или видеосервер YouTube не ответили. Если у вас есть свой профиль Xray, запустите его на порту 18790 и повторите проверку.");
        }
        catch
        {
            Stop();
            throw;
        }
        finally { Operation.Release(); }
    }

    internal static void Stop()
    {
        lock (ProcessLock) StopProcess();
    }

    internal static void Shutdown()
    {
        lock (ProcessLock)
        {
            _shuttingDown = true;
            StopProcess();
        }
    }

    private static YouTubeRoute MarkReady(YouTubeRoute route)
    {
        lock (ProcessLock)
        {
            if (_process is not { HasExited: false })
                throw new IOException("Локальный канал YouTube остановился.");
            _route = route;
            return route;
        }
    }

    private static void StartProcess(YouTubeRoute route)
    {
        lock (ProcessLock)
        {
            if (_shuttingDown) throw new OperationCanceledException();
            if (PortIsListening(Port))
                throw new IOException($"Порт {Port} занят другой программой. ProFix её не останавливал.");

            var core = Path.Combine(ProFixPaths.Engine, "xray", "xraycore.exe");
            if (!File.Exists(core)) throw new FileNotFoundException("Встроенный Xray не найден. Запустите установщик ProFix.");
            Directory.CreateDirectory(Folder);
            var config = Path.Combine(Folder, "youtube-proxy.json");
            File.WriteAllBytes(config, CreateConfiguration(route));
            _process = Process.Start(new ProcessStartInfo(core)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(core)!,
                ArgumentList = { "run", "--path", config }
            }) ?? throw new IOException("Не удалось запустить локальный канал YouTube.");
        }
    }

    private static void StopProcess()
    {
        _route = null;
        if (_process is not { } process) return;
        _process = null;
        using (process)
        {
            if (process.HasExited) return;
            process.Kill();
            if (!process.WaitForExit(2000))
                throw new IOException("Локальный канал YouTube не завершился вовремя.");
        }
    }

    private static bool PortIsListening(int port) =>
        IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(endpoint => endpoint.Port == port);

    private static async Task<bool> CheckRouteAsync(int port)
    {
        for (var attempt = 0; attempt < 20 && !PortIsListening(port); attempt++)
            await Task.Delay(100);
        if (!PortIsListening(port)) return false;

        using var handler = new HttpClientHandler
        {
            Proxy = new WebProxy($"http://{Loopback}:{port}"),
            UseCookies = false,
            AllowAutoRedirect = false
        };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(7) };
        var results = await Task.WhenAll(Probes.Select(async probe =>
        {
            try
            {
                using var response = await client.GetAsync(probe.Url, HttpCompletionOption.ResponseHeadersRead);
                return (int)response.StatusCode is >= 200 and < 400 ||
                    (probe.AcceptNotFound && response.StatusCode == HttpStatusCode.NotFound);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                return false;
            }
        }));
        return results.All(result => result);
    }

    internal static byte[] CreateConfiguration(YouTubeRoute route)
    {
        object allowedOutbound = route == YouTubeRoute.Direct
            ? new
            {
                protocol = "freedom",
                tag = "youtube-route",
                settings = new
                {
                    domainStrategy = "UseIPv4",
                    fragment = new { packets = "tlshello", length = "5-12", interval = "2-5" }
                }
            }
            : new
            {
                protocol = "http",
                tag = "youtube-route",
                settings = new { servers = new[] { new { address = Loopback, port = PersonalPort } } }
            };
        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            log = new { loglevel = "warning" },
            dns = new
            {
                servers = new[] { "https+local://1.1.1.1/dns-query", "https+local://8.8.8.8/dns-query" },
                queryStrategy = "UseIPv4"
            },
            inbounds = new[] { new { listen = Loopback, port = Port, protocol = "http", tag = "youtube-browser" } },
            outbounds = new[] { (object)new { protocol = "blackhole", tag = "deny" }, allowedOutbound },
            routing = new
            {
                domainStrategy = "AsIs",
                rules = new[]
                {
                    new
                    {
                        type = "field", inboundTag = new[] { "youtube-browser" },
                        domain = Domains, port = "443", outboundTag = "youtube-route"
                    }
                }
            }
        });
    }
}
