using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace NetFix.Services;

internal enum NetworkGoal { General, YouTube, Discord, Telegram, Spotify, Codex }
internal enum Reach { Ok, Redirect, Restricted, Busy, ServerError, Unexpected, Timeout, Dns, Tls, Offline }
internal record Endpoint(string Label, string Url);
internal record ProbeReading(string Label, Reach State, int? Code, long Ms)
{
    internal string Describe() => $"{Label} · " + (Code is int http ? $"HTTP {http}" : State switch
    {
        Reach.Dns => "ошибка DNS", Reach.Tls => "ошибка TLS", Reach.Timeout => "тайм-аут", _ => "нет ответа"
    }) + $" · {Ms} мс";
}
internal record NetworkReport(NetworkGoal Goal, bool Adapter, bool Dns, bool Zapret, int[] Pings,
    ProbeReading[] Baseline, ProbeReading[] Services)
{
    internal bool Internet => Baseline.Any(r => r.State == Reach.Ok);
    internal bool CanCustomize => Internet && Dns && Goal != NetworkGoal.General &&
        Services.Any(r => r.State is Reach.Ok or Reach.Offline or Reach.Timeout or Reach.Redirect) &&
        !Services.Any(r => r.State is Reach.Restricted or Reach.Busy or Reach.ServerError or Reach.Dns or Reach.Tls);

    internal string Measurements()
    {
        var times = Pings.Where(n => n >= 0).Order().ToArray();
        string ping = times.Length == 0 ? "ICMP без ответа" :
            $"ICMP {times.Length}/{Pings.Length} · {times[0]}–{times[^1]} мс";
        string dns = Dns && Services.Concat(Baseline).Any(r => r.State == Reach.Dns) ? "частично" : Dns ? "OK" : "без ответа";
        return $"Сеть {(Adapter ? "активна" : "не обнаружена")}   ·   DNS {dns}   ·   Zapret {(Zapret ? "запущен" : "выключен")}\n" +
            ping + " до 1.1.1.1\n" + string.Join("\n", Baseline.Concat(Services).Select(x => x.Describe()));
    }

    internal string Advice()
    {
        if (!Internet && !Adapter) return "Не обнаружил активного подключения. Проверь кабель или раздачу с телефона и повтори проверку.";
        if (!Dns && !Internet) return "DNS не ответил, контрольные сайты тоже. Проверь соединение и настройки DNS на адаптере. Смена стратегии сейчас не обоснована.";
        if (!Internet) return "Контрольные запросы не подтвердили доступ в интернет. Проверь, нужен ли вход в сеть Wi-Fi, и сравни с другой сетью. Службы не менялись.";
        var text = new StringBuilder();
        if (!Dns) text.AppendLine("Один контрольный DNS-запрос не прошёл. Проверь DNS до смены профиля.");
        if (Baseline.Any(x => x.State != Reach.Ok)) text.AppendLine("Ответил только один контрольный сайт. Интернет доступен частично.");
        var replies = Pings.Where(x => x >= 0).ToArray();
        if (replies.Length == 0) text.AppendLine("HTTPS отвечает. Отсутствие ответов ICMP само по себе не означает обрыв.");
        else if (replies.Max() - replies.Min() >= 60 || replies.Length < Pings.Length || replies.Min() > 150)
            text.AppendLine("Есть задержки или пропуски ICMP. Останови фоновые загрузки и сравни с другой сетью. Это короткая проба, не замер голосового канала.");
        foreach (var x in Services.Where(x => x.State == Reach.Dns))
            text.AppendLine($"{x.Label} — не удалось определить адрес. Открой «Диагностика доступности» и проверь DNS.");
        if (Services.Any(x => x.State == Reach.Tls)) text.AppendLine("Ошибка TLS. Проверь дату и время Windows. Не отключай проверку сертификатов.");
        if (Services.Any(x => x.State == Reach.Restricted)) text.AppendLine("Сайт ответил ограничением доступа. Проверь вход и доступность сервиса для аккаунта. Подбор стратегии остановлен.");
        if (Services.Any(x => x.State == Reach.Busy)) text.AppendLine("Сервис ограничил частоту запросов. Повтори позже.");
        if (Services.Any(x => x.State == Reach.ServerError)) text.AppendLine("Сервер ответил ошибкой 5xx. Повтори проверку позже.");
        foreach (var x in Services.Where(x => x.State is Reach.Timeout or Reach.Offline))
            text.AppendLine($"{x.Label} не отвечает напрямую. Возможны неполадки маршрута или самого сервиса.");
        if (Services.Any(x => x.State == Reach.Redirect)) text.AppendLine("Есть перенаправление. Конечная страница не проверена.");
        if (Services.Any(x => x.State == Reach.Unexpected)) text.AppendLine("Неожиданный код HTTP. Ответ сервера не подтверждает работоспособность функции.");
        if (Services.All(x => x.State == Reach.Ok)) text.AppendLine("Контрольные страницы ответили. Если проблема исчезла, оставь текущие настройки.");
        text.Append(Goal switch
        {
            NetworkGoal.YouTube => "Воспроизведение не проверялось. Если сайт открывается без видео, открой «Сервисы → Дополнительно → YouTube» и проверь видеосервер.",
            NetworkGoal.Discord => "HTTPS не проверяет голос. Для проблем с войсом выбери «Диагностика доступности → Голос Discord».",
            NetworkGoal.Spotify => "Проверь воспроизведение отдельно. В «Сервисы → Дополнительно → Spotify» есть проверка аудио.",
            NetworkGoal.Codex => "Проверялся прямой доступ. Для Codex через Xray проверь карточку Codex и наличие личного профиля Xray. Приложение не перезапускалось.",
            NetworkGoal.Telegram => "Проверялся Telegram Web. Для Desktop проверь TgWsProxy и подключение клиента в карточке Telegram.",
            _ => "Для подбора профиля выбери один сервис или напиши, что именно не открывается."
        });
        return text.ToString();
    }

    // Only constants, status codes and timings. Never include chat text, paths, account data or logs.
    internal string ForGpt() => $"Проверка ProFix · {Goal}\n{Measurements()}\n{Advice()}";
}

internal static class NetworkAdvisor
{
    internal static readonly NetworkGoal[] Targets = Enum.GetValues<NetworkGoal>().Where(g => g != NetworkGoal.General).ToArray();
    internal static NetworkGoal? Detect(string message)
    {
        var s = message.ToLowerInvariant().Replace('ё', 'е');
        bool Has(string pattern) => Regex.IsMatch(s, pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
        var goals = new List<NetworkGoal>();
        if (Has(@"youtube|юту[бп]|ютьюб|\byt\b|ютуб")) goals.Add(NetworkGoal.YouTube);
        if (Has(@"discord|дискор|дискорд|\bдс\b|войс")) goals.Add(NetworkGoal.Discord);
        if (Has(@"telegram|телег|\b(тг|tg)\b")) goals.Add(NetworkGoal.Telegram);
        if (Has(@"spotify|споти")) goals.Add(NetworkGoal.Spotify);
        if (Has(@"codex|кодекс|chatgpt|openai|гпт|\bgpt\b")) goals.Add(NetworkGoal.Codex);
        if (goals.Count == 1) return goals[0];
        return goals.Count > 1 || Has(@"запрет|zapret|сеть|сети|сетев|интерн|инет|пинг|потер|задерж|соедин|проверк|проверь|лаг|dns|днс|profix|профикс|конфиг|стратег|wi-fi")
            ? NetworkGoal.General : null;
    }

    internal static Endpoint[] For(NetworkGoal goal) => goal switch
    {
        NetworkGoal.YouTube => [new("YouTube", "https://www.youtube.com/"), new("Миниатюра", "https://i.ytimg.com/vi/M7lc1UVf-VE/default.jpg")],
        NetworkGoal.Discord => [new("Discord", "https://discord.com/"), new("Шлюз", "https://discord.com/api/v10/gateway")],
        NetworkGoal.Telegram => [new("Telegram Web", "https://web.telegram.org/"), new("Telegram", "https://telegram.org/")],
        NetworkGoal.Spotify => [new("Spotify", "https://open.spotify.com/"), new("Вход", "https://accounts.spotify.com/en/login")],
        NetworkGoal.Codex => [new("ChatGPT", "https://chatgpt.com/"), new("OpenAI", "https://openai.com/")],
        _ => Targets.Select(g => For(g)[0]).ToArray()
    };

    internal static Reach Classify(int code) => code switch
    {
        >= 200 and < 300 => Reach.Ok, >= 300 and < 400 => Reach.Redirect,
        401 or 403 or 451 => Reach.Restricted, 429 => Reach.Busy, >= 500 => Reach.ServerError,
        _ => Reach.Unexpected
    };

    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false, UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(4),
        PooledConnectionLifetime = TimeSpan.FromSeconds(15), MaxConnectionsPerServer = 2,
        MaxResponseHeadersLength = 64, MaxResponseDrainSize = 0
    }) { Timeout = TimeSpan.FromSeconds(6) };

    internal static async Task<ProbeReading> Measure(Endpoint target, CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        ProbeReading Result(Reach state, int? code = null) => new(target.Label, state, code, clock.ElapsedMilliseconds);
        try
        {
            using var response = await Client.GetAsync(target.Url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            int code = (int)response.StatusCode;
            return Result(Classify(code), code);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return Result(Reach.Timeout); }
        catch (HttpRequestException ex)
        {
            return Result(ex.HttpRequestError switch
            {
                HttpRequestError.NameResolutionError => Reach.Dns, HttpRequestError.SecureConnectionError => Reach.Tls,
                _ => Reach.Offline
            });
        }
    }

    private static async Task<bool> Resolve(CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(4));
        try { return (await Dns.GetHostAddressesAsync("www.microsoft.com", limit.Token)).Length > 0; }
        catch (SocketException) { return false; }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { return false; }
    }

    private static async Task<int[]> Sample(CancellationToken cancel)
    {
        var samples = new int[4];
        using var ping = new Ping();
        for (int i = 0; i < samples.Length; i++)
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                var response = await ping.SendPingAsync(IPAddress.Parse("1.1.1.1"), 900);
                samples[i] = response.Status == IPStatus.Success ? (int)response.RoundtripTime : -1;
            }
            catch (Exception ex) when (ex is PingException or SocketException or InvalidOperationException) { samples[i] = -1; }
            if (i < 3) await Task.Delay(350, cancel);
        }
        return samples;
    }

    internal static async Task<NetworkReport> CheckAsync(NetworkGoal goal, bool zapret, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        bool adapter = NetworkInterface.GetIsNetworkAvailable();
        var dns = Resolve(token);
        var pings = Sample(token);
        var controls = Task.WhenAll(Measure(new("Microsoft", "https://www.microsoft.com/"), token),
            Measure(new("Cloudflare", "https://www.cloudflare.com/cdn-cgi/trace"), token));
        var sites = Task.WhenAll(For(goal).Select(site => Measure(site, token)));
        await Task.WhenAll(dns, pings, controls, sites);
        token.ThrowIfCancellationRequested();
        return new(goal, adapter, await dns, zapret, await pings, await controls, await sites);
    }
}
