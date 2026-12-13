using System.IO;
using System.Windows;
using System.Windows.Controls;
using NetFix.Models;
using NetFix.Services;

namespace NetFix;

public partial class MainWindow
{
    private bool _personalStartRunning;

    private void ShowForkNotice()
    {
        string marker = Path.Combine(ProFixPaths.Data, ".fork-notice-acknowledged");
        if (File.Exists(marker)) return;
        System.Windows.MessageBox.Show(
            "ВНИМАНИЕ! Вы запускаете неофициальный форк программы NetFix. Оригинальный автор (rupleide) не имеет отношения к этой сборке, не гарантирует её безопасность и не оказывает поддержку. Оригинальный чистый NetFix доступен по адресу: github.com/rupleide/NetFix",
            ProFixPaths.Attribution, MessageBoxButton.OK, MessageBoxImage.Information);
        Directory.CreateDirectory(ProFixPaths.Data);
        File.WriteAllText(marker, "1");
    }

    private void EnsurePersonalStrategy()
    {
        try { PersonalProfile.AddStrategy(ZapretPaths.RootV2); }
        catch (IOException ex) { AppendLog($"Zapret: {ex.Message}", "warn"); }
        catch (UnauthorizedAccessException ex) { AppendLog($"Zapret: {ex.Message}", "warn"); }
    }

    private void PersonalMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    private async void StartSelectedZapret_Click(object sender, RoutedEventArgs e) =>
        await StartPersonalProfileAsync(includeTelegramAndCodex: false);

    private async void PersonalBundle_Click(object sender, RoutedEventArgs e) =>
        await StartPersonalProfileAsync(includeTelegramAndCodex: true);

    private async void PersonalCodex_Click(object sender, RoutedEventArgs e)
    {
        if (_personalStartRunning) return;
        _personalStartRunning = true;
        try { await OpenPersonalCodexAsync(); }
        catch (Exception ex) { AppendLog($"Codex: {ex.Message}", "error"); }
        finally { _personalStartRunning = false; }
    }

    private async Task StartPersonalProfileAsync(bool includeTelegramAndCodex)
    {
        if (_personalStartRunning || _isInstalling || _backupOperationRunning || ZapretSwitchService.IsSwitching) return;
        _personalStartRunning = true;
        try
        {
            if (ZapretServiceController.HasExternalWinws())
                throw new InvalidOperationException("Сначала выключите Zapret в другой программе.");
            string? service = _settings.ZapretPath;
            if (string.IsNullOrWhiteSpace(service) || !File.Exists(service))
                throw new InvalidOperationException("Укажите путь к Zapret в настройках ProFix.");
            var cache = ZapretConfigService.LoadCache() ?? new ZapretConfigCache();
            string strategy = string.IsNullOrWhiteSpace(cache.CurrentConfig) ? "general.bat" : cache.CurrentConfig;
            if (Path.GetFileName(strategy) != strategy || !strategy.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) ||
                strategy.Equals("service.bat", StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(Path.Combine(Path.GetDirectoryName(service)!, strategy)))
                throw new InvalidOperationException("Выберите доступную стратегию в «Сервисы → Стратегия».");
            if (!await ZapretConfigService.ApplyConfigAsync(service, strategy))
                throw new InvalidOperationException(ZapretConfigService.LastApplyError ?? "Стратегия Zapret не запустилась.");
            if (cache.CurrentConfig != strategy)
            {
                cache.CurrentConfig = strategy;
                ZapretConfigService.SaveCache(cache);
            }
            AppendLog($"Zapret запущен. Стратегия — {cache.GetDisplayName(strategy)}.", "ok");
            UpdateSelectedConfigDisplay();
            UpdateActiveApps();

            if (includeTelegramAndCodex)
            {
                try { StartPersonalTelegram(); }
                catch (Exception ex) { AppendLog($"TgWsProxy: {ex.Message}", "error"); }
                await OpenPersonalCodexAsync();
            }
        }
        catch (Exception ex) { AppendLog($"Запуск ProFix: {ex.Message}", "error"); }
        finally { _personalStartRunning = false; }
    }

    private void StartPersonalTelegram()
    {
        if (TgWsProxySettingsService.IsRunning())
        {
            AppendLog("TgWsProxy уже запущен.", "ok");
            return;
        }

        if (!File.Exists(_settings.TgWsProxyPath))
        {
            string bundled = Path.Combine(ProFixPaths.Engine, "telegram", "TgWsProxy.exe");
            if (!File.Exists(bundled)) throw new FileNotFoundException("Встроенный TgWsProxy не найден.");
            _settings.TgWsProxyPath = bundled;
            if (!SettingsService.Save(_settings)) throw new IOException("Не удалось сохранить путь к TgWsProxy.");
            TgWsBox.Text = bundled;
        }
        StartTgWsProxyWithActivation();
    }

    private async Task OpenPersonalCodexAsync()
    {
        if (!File.Exists(Path.Combine(ProFixPaths.Engine, "xray", "xray-local.json")))
        {
            AppendLog("Для Codex через Xray сохраните свой профиль в папке ProFix как engine/xray/xray-local.json.", "warn",
                activityText: "Для Codex нужен профиль Xray.");
            return;
        }
        string launcher = Path.Combine(ProFixPaths.Engine, "Launch-Personal-Codex.cmd");
        if (!File.Exists(launcher)) throw new FileNotFoundException("Запуск Codex отсутствует в папке engine.");

        string request = Guid.NewGuid().ToString("N");
        string result = Path.Combine(ProFixPaths.Engine, $"codex-{request}.exit");
        string log = Path.Combine(ProFixPaths.Engine, $"codex-{request}.log");
        string status = Path.ChangeExtension(result, ".status");
        AppendLog("Codex: проверяю локальный Xray и запущенное приложение.", "info");
        await UserLauncher.OpenCommandInUserSessionAsync(ProFixPaths.Engine, $"/d /c Launch-Personal-Codex.cmd {request}");

        var deadline = DateTime.UtcNow.AddMinutes(4);
        string phase = "";
        try
        {
            while (!File.Exists(result) && DateTime.UtcNow < deadline)
            {
                string current = await ReadCodexPhaseAsync(status);
                if (current.Length > 0 && current != phase)
                {
                    phase = current;
                    if (phase == "waiting")
                        AppendLog("Codex уже открыт без прокси ProFix. Полностью закройте его через «Файл → Выход» или через трей. ProFix сам откроет Codex через Xray, как только приложение закроется. Ожидание до 3 минут.", "warn",
                            activityText: "Закройте Codex. ProFix откроет его сам.");
                    else if (phase == "starting")
                        AppendLog("Открываю настольный Codex через Xray…", "info");
                }
                await Task.Delay(500);
            }
            if (!File.Exists(result)) throw new TimeoutException("Запуск Codex не вернул результат.");

            string code = (await File.ReadAllTextAsync(result)).Trim();
            if (code == "0")
            {
                string finalPhase = await ReadCodexPhaseAsync(status);
                AppendLog(finalPhase == "already"
                    ? "Codex уже был запущен через Xray (порт 18790)."
                    : "Настольный Codex запущен через Xray (порт 18790).", "ok");
                File.Delete(log);
            }
            else if (code == "2")
                AppendLog("Codex не закрылся за 3 минуты. Выйдите из него через «Файл → Выход» и повторите запуск из ProFix.", "warn",
                    activityText: "Codex остался открыт. Повторите запуск.");
            else
                AppendLog($"Codex не запустился через Xray (код {code}). Подробности в engine/{Path.GetFileName(log)}.", "error");
        }
        finally
        {
            File.Delete(result);
            File.Delete(status);
        }
    }

    private static async Task<string> ReadCodexPhaseAsync(string path)
    {
        try { return File.Exists(path) ? (await File.ReadAllTextAsync(path)).Trim() : ""; }
        catch (IOException) { return ""; }
    }
}
