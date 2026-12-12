using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;

namespace NetFix.Services;

internal enum ProbeTone { Good, Notice, Warning }
internal sealed record DashboardResult(string Name, string Status, string Note, string Route, int? Milliseconds, ProbeTone Tone);

internal static class DashboardProbe
{
    private const int XrayPort = 18790;
    internal const string PingHost = "1.1.1.1";
    private static readonly HttpClient Direct = CreateClient(null);
    private static readonly HttpClient Xray = CreateClient(new WebProxy($"http://127.0.0.1:{XrayPort}"));

    private static HttpClient CreateClient(IWebProxy? proxy) => new(new SocketsHttpHandler
    {
        UseProxy = proxy is not null,
        Proxy = proxy,
        UseCookies = false,
        AllowAutoRedirect = false,
        ConnectTimeout = TimeSpan.FromSeconds(4),
        PooledConnectionLifetime = TimeSpan.FromSeconds(25)
    }) { Timeout = TimeSpan.FromSeconds(7) };

    internal static async Task<DashboardResult[]> CheckAsync(CancellationToken cancel)
    {
        var sockets = ConnectionAnalysisService.GetRawSocketsForPid(0);
        bool IsOwnedListener(string processName, int port, bool loopbackOnly)
        {
            var processes = Process.GetProcessesByName(processName);
            try
            {
                var ids = processes.Select(process => process.Id).ToHashSet();
                return sockets.Any(socket => socket.LocalPort == port && socket.State == "LISTENING" &&
                    socket.Protocol.StartsWith("TCP", StringComparison.Ordinal) && ids.Contains(socket.ProcessId) &&
                    (!loopbackOnly || IsLoopback(socket.LocalAddress)));
            }
            finally
            {
                foreach (var process in processes) process.Dispose();
            }
        }

        bool xrayListening = IsOwnedListener("xraycore", XrayPort, loopbackOnly: true);
        int telegramPort = TgWsProxySettingsService.GetPort();
        bool telegramListening = IsOwnedListener("TgWsProxy", telegramPort, loopbackOnly: false);
        bool telegramClient = telegramListening && sockets.Any(socket => socket.State == "ESTABLISHED" &&
            socket.RemotePort == telegramPort && IsLoopback(socket.RemoteAddress));
        return await Task.WhenAll(
            ProbeYouTubeAsync(xrayListening, cancel),
            ProbeDiscordAsync(cancel),
            ProbeTelegramAsync(telegramListening, telegramClient, telegramPort, cancel),
            ProbeCodexAsync(xrayListening, cancel)).ConfigureAwait(false);
    }

    private static bool IsLoopback(string address) => IPAddress.TryParse(address, out var ip) && IPAddress.IsLoopback(ip);

    private static async Task<DashboardResult> ProbeYouTubeAsync(bool xray, CancellationToken cancel)
    {
        var (code, elapsed, error) = await RequestAsync(Direct, SiteProbe.YouTube.Url, cancel).ConfigureAwait(false);
        string route = "Системный маршрут";
        if (!IsSuccess(code) && xray)
        {
            (code, elapsed, error) = await RequestAsync(Xray, SiteProbe.YouTube.Url, cancel).ConfigureAwait(false);
            route = "Через Xray";
        }
        return new("YouTube", IsSuccess(code) ? "Сайт доступен" : "Нет подтверждения",
            code.HasValue ? $"HTTP {code} · видео не проверялось" : error, route, elapsed,
            IsSuccess(code) ? ProbeTone.Good : ProbeTone.Warning);
    }

    private static async Task<DashboardResult> ProbeDiscordAsync(CancellationToken cancel)
    {
        var (code, elapsed, error) = await RequestAsync(Direct, "https://discord.com/api/v10/gateway", cancel).ConfigureAwait(false);
        return new("Discord", IsSuccess(code) ? "API доступен" : "API не ответил успешно",
            IsSuccess(code) ? "Голос не проверялся" : code.HasValue ? $"HTTP {code} · голос не проверялся" : error,
            "Запрос к шлюзу Discord", elapsed, IsSuccess(code) ? ProbeTone.Good : ProbeTone.Warning);
    }

    private static async Task<DashboardResult> ProbeTelegramAsync(bool listening, bool connected, int port, CancellationToken cancel)
    {
        var (code, elapsed, error) = await RequestAsync(Direct, SiteProbe.Telegram.Url, cancel).ConfigureAwait(false);
        string note = code.HasValue ? $"Telegram Web · HTTP {code}" : $"Telegram Web · {error}";
        string status = connected ? "Клиент подключён к прокси" : listening ? "TgWsProxy слушает" : "TgWsProxy не слушает";
        return new("Telegram", status, note, listening ? $"Локальный порт {port}" : "Проверка Telegram Web", elapsed,
            connected ? ProbeTone.Good : listening || IsSuccess(code) ? ProbeTone.Notice : ProbeTone.Warning);
    }

    private static async Task<DashboardResult> ProbeCodexAsync(bool xray, CancellationToken cancel)
    {
        string route = $"Xray · 127.0.0.1:{XrayPort}";
        if (!xray) return new("Codex", "Прокси не слушает", "Выберите «Запуск → Открыть Codex через Xray»", route, null, ProbeTone.Warning);
        var (code, elapsed, error) = await RequestAsync(Xray, "https://chatgpt.com/", cancel).ConfigureAwait(false);
        return new("Codex", IsSuccess(code) ? "ChatGPT доступен через Xray" : "Связь через Xray не подтверждена",
            code.HasValue ? $"HTTP {code} · проверка сайта" : error, route, elapsed, IsSuccess(code) ? ProbeTone.Good : ProbeTone.Warning);
    }

    private static bool IsSuccess(int? code) => code is >= 200 and < 400;

    internal static async Task<string[]> CheckSpotifyAsync()
    {
        return await Task.WhenAll(
            DescribeAsync("Плеер", "https://open.spotify.com/"),
            DescribeAsync("Вход", "https://accounts.spotify.com/en/login"),
            DescribeAsync("CDN аудио", "https://audio-ak-spotify-com.akamaized.net/")).ConfigureAwait(false);

        static async Task<string> DescribeAsync(string name, string url)
        {
            var (code, _, error) = await RequestAsync(Direct, url, CancellationToken.None).ConfigureAwait(false);
            return code.HasValue ? $"{name} · HTTP {code}" : $"{name} · {error}";
        }
    }

    private static async Task<(int? Code, int? Milliseconds, string Error)> RequestAsync(HttpClient client, string url, CancellationToken cancel)
    {
        var timer = Stopwatch.StartNew();
        try
        {
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
            return ((int)response.StatusCode, (int)timer.ElapsedMilliseconds, "");
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            return (null, null, "тайм-аут");
        }
        catch (HttpRequestException ex)
        {
            return (null, null, ex.HttpRequestError == HttpRequestError.NameResolutionError
                ? "DNS не вернул адрес" : "ошибка соединения");
        }
    }

    internal static async Task<int?> SamplePingAsync()
    {
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(PingHost, 1500).ConfigureAwait(false);
            return reply.Status == IPStatus.Success ? (int)reply.RoundtripTime : null;
        }
        catch (PingException) { return null; }
    }
}
