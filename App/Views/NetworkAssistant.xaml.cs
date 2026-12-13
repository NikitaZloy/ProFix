using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NetFix.Services;
using Button = System.Windows.Controls.Button;
using UserControl = System.Windows.Controls.UserControl;
using Color = System.Windows.Media.Color;
using HorizontalAlignment = System.Windows.HorizontalAlignment;

namespace NetFix.Views;

public partial class NetworkAssistant : UserControl
{
    internal Action? Back;
    internal Action<bool>? Strategies;
    internal Func<bool>? IsBusy;
    private NetworkReport? _report;
    private AdvisorProfile? _plan;
    private CancellationTokenSource? _active;
    private int _generation;
    private string? _previous;
    private bool _saving;
    private const string Ready = "Локальный режим · выбери сервис или опиши проблему";

    public NetworkAssistant()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) { _active?.Cancel(); ClosePreview(); }
        };
        Unloaded += (_, _) => { _active?.Cancel(); ClosePreview(); };
    }

    private void Say(string text, bool user = false, string author = "ProFix")
    {
        var stack = new StackPanel();
        if (!user) stack.Children.Add(new TextBlock
        {
            Text = author, FontSize = 11, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 5),
            Foreground = (System.Windows.Media.Brush)FindResource("BrushTextSecondary")
        });
        stack.Children.Add(new TextBlock
        {
            Text = text, TextWrapping = TextWrapping.Wrap, LineHeight = 20, FontSize = 13.5,
            Foreground = (System.Windows.Media.Brush)FindResource("BrushTextPrimary")
        });
        Messages.Children.Add(new Border
        {
            HorizontalAlignment = user ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            Background = user ? new SolidColorBrush(Color.FromArgb(42, 133, 120, 245)) : (System.Windows.Media.Brush)FindResource("BrushSurface"),
            CornerRadius = user ? new CornerRadius(17,17,4,17) : new CornerRadius(17,17,17,4),
            Child = stack, MaxWidth = user ? 460 : 636, Padding = new Thickness(16, 11, 16, 12), Margin = new Thickness(0, 0, 0, 10)
        });
        if (Messages.Children.Count > 18) Messages.Children.RemoveAt(0);
        Welcome.Visibility = Visibility.Collapsed;
        Scroll.ScrollToEnd();
    }

    private void Controls()
    {
        bool working = _active != null;
        Send.Content = working ? "Отменить" : "Проверить";
        Send.IsEnabled = !_saving;
        Ask.IsEnabled = Services.IsEnabled = Welcome.IsEnabled = !working;
        Actions.Visibility = !working && _report != null && !Preview.IsVisible ? Visibility.Visible : Visibility.Collapsed;
        Save.Visibility = _plan == null ? Visibility.Collapsed : Visibility.Visible;
        Choose.Visibility = _generation != 0 ? Visibility.Visible : Visibility.Collapsed;
        FullTest.Visibility = _report?.Internet == true && _generation != 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task Run(string status, Func<CancellationToken,Task> work)
    {
        if (_active != null) return;
        using var request = new CancellationTokenSource();
        _active = request;
        Status.Text = status;
        Controls();
        try { await work(request.Token); }
        catch (OperationCanceledException) { Status.Text = request.IsCancellationRequested ? "Проверка отменена" : "Истекло время ожидания. Повтори позже."; }
        catch (Exception ex)
        {
            Status.Text = "Операция не завершена. Повтори проверку или открой журнал.";
            ServiceDebugLog.Write("advisor", ex.GetType().Name);
        }
        finally { _active = null; _saving = false; Controls(); }
    }

    private async Task Check(string question)
    {
        if (_active != null) return;
        ClosePreview();
        var goal = string.IsNullOrWhiteSpace(question) ? NetworkGoal.General : NetworkAdvisor.Detect(question);
        if (goal == null && _report != null && question.Trim().ToLowerInvariant() is "повтори" or "снова" or "еще раз" or "ещё раз")
            goal = _report.Goal;
        Say(string.IsNullOrWhiteSpace(question) ? "Проверить интернет" : question, true);
        _plan = null; _report = null; _generation = 0;
        Controls();
        if (goal == null)
        {
            Say("Помогаю с интернетом и настройками ProFix. Выбери сервис ниже или напиши «проверь интернет».");
            Status.Text = Ready;
            return;
        }
        await Run("Проверяю DNS, задержку и доступ по HTTPS…", async token =>
        {
            var report = await Task.Run(() => NetworkAdvisor.CheckAsync(goal.Value, DiagnosticsEngine.CheckAppStatus().ZapretRunning, token), token);
            token.ThrowIfCancellationRequested();
            _report = report;
            Say(report.Measurements(), author: "Прямое соединение");
            Say(report.Advice());
            Status.Text = "Проверка завершена · настройки не менялись";
            int version = ZapretPaths.Active;
            if (!ZapretPaths.IsInstalled(version)) return;
            _generation = version;
            if (!report.CanCustomize) return;
            var (candidate, previous) = await Task.Run(() =>
            {
                var cache = ZapretConfigService.LoadCache();
                return (AdvisorProfile.Plan(report, ZapretPaths.RootFor(version), cache), cache?.CurrentConfig);
            }, token);
            token.ThrowIfCancellationRequested();
            if (candidate == null || version != ZapretPaths.Active)
            {
                Say("Совместимый шаблон не найден. Проверь установленную версию Zapret и открой «Тест стратегий».");
                return;
            }
            _plan = candidate;
            _previous = previous;
            string info = candidate.Measured ? "У шаблона есть успешные тесты этого сервиса в сохранённых результатах." :
                "Успешных замеров этого сервиса для шаблона нет. Для точного подбора сначала выполни «Тест стратегий», затем «Проверить снова».";
            Say($"Zapret {version} · {candidate.Template}\n{info}\nОтдельный список для {report.Goal} — {string.Join(", ", candidate.Domains)}.\n«Создать профиль» добавит вариант в избранное. Он ещё не проверен и не включится сам.", author: "Предложение");
        });
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_plan is not { } plan || _report is not { } report || _active != null) return;
        if (IsBusy?.Invoke() == true || ZapretPaths.Active != _generation || !ZapretPaths.IsInstalled(_generation))
        { Status.Text = "Дождись завершения других операций со стратегиями и повтори проверку."; return; }
        _saving = true;
        await Run("Сохраняю профиль…", async token =>
        {
            int version = _generation;
            string root = ZapretPaths.RootFor(version);
            string cachePath = Path.Combine(ProFixPaths.Data, ZapretPaths.ConfigCacheFileName(version));
            bool saved = await Task.Run(() =>
            {
                var cache = AdvisorProfile.ReadCache(cachePath);
                if (AdvisorProfile.Plan(report, root, cache)?.Id != plan.Id || (cache.CurrentConfig ?? "") != (_previous ?? "")) return false;
                token.ThrowIfCancellationRequested();
                plan.Register(root, cachePath);
                return true;
            }, token);
            _plan = null;
            if (!saved) { Status.Text = "Конфигурация изменилась. Повтори проверку."; return; }
            string rollback = string.IsNullOrWhiteSpace(_previous) ? "При необходимости выключи Zapret." : $"Для возврата выбери «{_previous}» и нажми «Применить».";
            Say($"Профиль «{plan.Title}» добавлен в избранное.\n1. Открой «К стратегиям» и выбери «{plan.Title}».\n2. Проверь конфиг и нажми «Применить». Соединение может ненадолго прерваться.\n3. Вернись сюда, нажми «Проверить снова» и проверь сам сервис.\n{rollback}", author: "Профиль сохранён");
            Status.Text = "Текущая стратегия не менялась";
        });
    }

    private void ClosePreview() { KeyBox.Clear(); Preview.Visibility = Visibility.Collapsed; Payload.Clear(); Controls(); }
    private void Gpt_Click(object sender, RoutedEventArgs e)
    {
        if (_report == null) return;
        Payload.Text = _report.ForGpt();
        Preview.Visibility = Visibility.Visible;
        Controls();
        Scroll.ScrollToEnd();
    }
    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try { System.Windows.Clipboard.SetText(AdvisorExplanation.Instructions + "\n\n" + Payload.Text); Status.Text = "Отчёт скопирован. Вставь его в свой чат ChatGPT."; }
        catch (System.Runtime.InteropServices.COMException) { Status.Text = "Буфер обмена занят. Выдели отчёт и скопируй вручную."; }
    }
    private async void Explain_Click(object sender, RoutedEventArgs e)
    {
        if (_report is not { } report || _active != null) return;
        var key = KeyBox.Password.Trim();
        if (key.Length < 16 || key.Any(char.IsWhiteSpace)) { Status.Text = "Введи личный ключ API или скопируй отчёт."; return; }
        ClosePreview();
        await Run("GPT анализирует результаты…", async token =>
        {
            string answer = await AdvisorExplanation.RequestAsync(report, key, token);
            token.ThrowIfCancellationRequested();
            Say(answer, author: "OpenAI API · GPT-5 mini");
            Status.Text = "Запрос завершён · ответы не выполняются как команды";
        });
    }
    private void Dismiss_Click(object sender, RoutedEventArgs e) => ClosePreview();
    private async void General_Click(object sender, RoutedEventArgs e) => await Check("");
    private async void Service_Click(object sender, RoutedEventArgs e) => await Check((string)((Button)sender).Content);
    private async void Retry_Click(object sender, RoutedEventArgs e)
    {
        if (_report is { } report) await Check(report.Goal == NetworkGoal.General ? "" : report.Goal.ToString());
    }
    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        if (_active != null) { if (!_saving) _active.Cancel(); return; }
        string question = Ask.Text.Trim(); Ask.Clear();
        await Check(question);
    }
    private void Ask_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        Send_Click(sender, e);
    }
    private void Choose_Click(object sender, RoutedEventArgs e) => Strategies?.Invoke(false);
    private void FullTest_Click(object sender, RoutedEventArgs e) => Strategies?.Invoke(true);
    private void Back_Click(object sender, RoutedEventArgs e) { if (!_saving) Back?.Invoke(); }
    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (_active != null) { if (!_saving) _active.Cancel(); return; }
        _report = null; _plan = null; _previous = null; _generation = 0;
        Messages.Children.Clear(); Ask.Clear(); ClosePreview();
        Welcome.Visibility = Visibility.Visible; Status.Text = Ready;
    }
}
