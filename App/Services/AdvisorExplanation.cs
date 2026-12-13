using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace NetFix.Services;

internal static class AdvisorExplanation
{
    internal const string Instructions = "Объясни по-русски кратко только диагностику сети ProFix. Дай до трёх действий через интерфейс ProFix, затем проверку результата. Не предлагай команд, ссылок, загрузок, отключения защиты или обхода ограничений аккаунта. Не выдавай сбой сайта за доказательство блокировки. Ты не меняешь настройки.";
    private static readonly HttpClient Api = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(10),
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    }) { Timeout = TimeSpan.FromSeconds(90), MaxResponseContentBufferSize = 128 * 1024 };

    internal static async Task<string> RequestAsync(NetworkReport report, string key, CancellationToken token, HttpClient? testClient = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/responses");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Trim());
        request.Content = JsonContent.Create(new
        {
            model = "gpt-5-mini", reasoning = new { effort = "high" }, store = false, max_output_tokens = 3000,
            instructions = Instructions, input = report.ForGpt()
        });
        using var response = await (testClient ?? Api).SendAsync(request, token);
        if (!response.IsSuccessStatusCode)
            return response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => "API не принял ключ. Локальная диагностика остаётся доступной.",
                HttpStatusCode.TooManyRequests => "Достигнут лимит API. Проверь квоту или повтори позже.",
                _ => $"Ответ API · HTTP {(int)response.StatusCode}. Используй локальный разбор."
            };
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
        if (json.RootElement.TryGetProperty("output", out var output) && output.ValueKind == JsonValueKind.Array)
            foreach (var item in output.EnumerateArray())
                if (item.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
                    foreach (var part in content.EnumerateArray())
                        if (part.TryGetProperty("type", out var type) && type.GetString() == "output_text" &&
                            part.TryGetProperty("text", out var text) && text.GetString() is { Length: > 0 } answer)
                            return answer[..Math.Min(answer.Length, 4000)];
        return "Не получил полного объяснения. Локальный результат сохранён на экране.";
    }
}
