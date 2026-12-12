using System.Windows;
using NetFix.Services;

namespace NetFix;

public partial class MainWindow
{
    private bool _youtubeBrowserChecking;

    private void YoutubeBrowser_Click(object sender, RoutedEventArgs e)
    {
        var route = YouTubeBrowserProxy.ActiveRoute;
        var message = "Канал работает вместе с SIMPLE FAKE и другими стратегиями Zapret. "
            + "ProFix проверит YouTube напрямую и при необходимости попробует уже запущенный личный Xray."
            + "\n\n"
            + "Откройте папку расширения через ссылку ниже. В Edge откройте edge://extensions/, "
            + "в Chrome — chrome://extensions/. Включите режим разработчика, нажмите «Загрузить распакованное расширение» "
            + "и выберите папку extension. Затем нажмите значок расширения в браузере, чтобы появился ON."
            + "\n\n"
            + "Выключите старое расширение «YouTube через ProFix» и другие прокси-расширения, если они уже управляют прокси браузера.";

        ShowDialogCard("YouTube для ProFix", message, "LucideDownload", DialogTone.Normal,
            route.HasValue ? "Проверить канал" : "Запустить и проверить",
            () => _ = StartYoutubeBrowserAsync(remember: true),
            route.HasValue ? "Выключить канал" : "Закрыть",
            route.HasValue ? StopYoutubeBrowser : null,
            linkText: "Открыть папку расширения",
            onLink: OpenYoutubeExtensionFolder, width: 455);
    }

    private void OpenYoutubeExtensionFolder()
    {
        try { UserLauncher.Open(YouTubeBrowserProxy.PrepareExtension()); }
        catch (Exception ex) { AppendLog($"Расширение YouTube: {ex.Message}", "error"); }
    }

    private async Task StartYoutubeBrowserAsync(bool remember)
    {
        if (_youtubeBrowserChecking) return;
        _youtubeBrowserChecking = true;
        YoutubeBrowserButton.IsEnabled = false;
        YoutubeBrowserStatus.Text = "Проверяю сайт, миниатюры и видеосервер YouTube…";
        try
        {
            YouTubeBrowserProxy.PrepareExtension();
            var route = await YouTubeBrowserProxy.StartOrCheckAsync();
            var label = route == YouTubeRoute.Direct ? "локальный маршрут" : "личный Xray";
            YoutubeBrowserStatus.Text = $"Проверка пройдена · {label}. Включите расширение в браузере.";
            AppendLog($"YouTube: сайт, миниатюры и видеосервер доступны через {label}.", "ok");
            if (remember && !_settings.YouTubeBrowserEnabled)
            {
                _settings.YouTubeBrowserEnabled = true;
                if (!SettingsService.Save(_settings))
                    AppendLog("YouTube: не удалось сохранить запуск канала в настройках.", "warn");
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            YoutubeBrowserStatus.Text = "Канал не запущен. Подробности в журнале.";
            AppendLog($"YouTube: {ex.Message}", "warn");
        }
        finally
        {
            _youtubeBrowserChecking = false;
            YoutubeBrowserButton.IsEnabled = true;
        }
    }

    private void StopYoutubeBrowser()
    {
        try
        {
            YouTubeBrowserProxy.Stop();
            _settings.YouTubeBrowserEnabled = false;
            if (!SettingsService.Save(_settings))
                AppendLog("YouTube: не удалось сохранить отключение канала в настройках.", "warn");
            YoutubeBrowserStatus.Text = "Локальный канал выключен";
            AppendLog("Локальный канал YouTube остановлен.", "info");
        }
        catch (Exception ex) { AppendLog($"YouTube: {ex.Message}", "error"); }
    }
}
