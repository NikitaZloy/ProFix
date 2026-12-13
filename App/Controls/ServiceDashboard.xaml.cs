using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using NetFix.Services;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using UserControl = System.Windows.Controls.UserControl;

namespace NetFix.Controls;

public partial class ServiceDashboard : UserControl
{
    private static readonly string[] Names = ["YouTube", "Discord", "Telegram", "Codex"];
    private static readonly string[] Icons =
    [
        "M3,5 H17 V15 H3 Z M8,7.5 L12,10 8,12.5 Z",
        "M5,13 L8,6 12,15 15,8.5 18,13 M2,13 H5 M18,13 H21",
        "M2,8 L19,2 15,17 10,13 7,16 8,10 Z M8,10 L17,4",
        "M7,4 L2,9 7,14 M13,4 L18,9 13,14 M11,4 L9,14"
    ];
    private static readonly Color[] Accents =
    [
        ThemeService.Rgb(244, 140, 157), ThemeService.Rgb(166, 151, 246),
        ThemeService.Rgb(115, 193, 244), ThemeService.Rgb(115, 218, 183)
    ];
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Queue<LatencySample> _samples = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private CancellationTokenSource? _check;
    private bool _sampling;
    private long _lastCheck;

    public ServiceDashboard()
    {
        InitializeComponent();
        RenderCards(Names.Select(name => new DashboardResult(name, "Ожидает проверки", "", "", null, ProbeTone.Notice)));
        _timer.Tick += async (_, _) => await TickAsync();
        Loaded += async (_, _) => await UpdateVisibilityAsync();
        IsVisibleChanged += async (_, _) => await UpdateVisibilityAsync();
        Unloaded += (_, _) => Stop();
    }

    private async Task UpdateVisibilityAsync()
    {
        if (!IsLoaded || !IsVisible)
        {
            Stop();
            return;
        }
        if (_timer.IsEnabled) return;
        _timer.Start();
        bool fresh = _lastCheck != 0 && Stopwatch.GetElapsedTime(_lastCheck) < TimeSpan.FromSeconds(20);
        await Task.WhenAll(TickAsync(), fresh ? Task.CompletedTask : CheckAsync());
    }

    private void Stop()
    {
        _timer.Stop();
        _check?.Cancel();
        _check = null;
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await CheckAsync();

    private async Task CheckAsync()
    {
        if (_check is not null) return;
        using var request = new CancellationTokenSource();
        _check = request;
        RefreshButton.IsEnabled = false;
        RefreshButton.Content = "Проверяю…";
        LastCheck.Text = "Проверяю доступность сервисов";
        try
        {
            var results = await Task.Run(() => DashboardProbe.CheckAsync(request.Token), request.Token);
            if (request.IsCancellationRequested) return;
            RenderCards(results);
            _lastCheck = Stopwatch.GetTimestamp();
            LastCheck.Text = $"Последняя проверка · {DateTime.Now:HH:mm:ss}";
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex)
        {
            ServiceDebugLog.Write("dashboard", ex.Message);
            LastCheck.Text = "Проверка не завершилась. Повторите попытку.";
        }
        finally
        {
            if (ReferenceEquals(_check, request))
            {
                _check = null;
                RefreshButton.IsEnabled = true;
                RefreshButton.Content = "Проверить сервисы";
            }
        }
    }

    private async Task TickAsync()
    {
        if (_sampling || Window.GetWindow(this) is { WindowState: WindowState.Minimized }) return;
        _sampling = true;
        double started = _clock.Elapsed.TotalSeconds;
        try
        {
            var latency = await DashboardProbe.SamplePingAsync();
            _samples.Enqueue(new(started, latency));
            double now = _clock.Elapsed.TotalSeconds;
            while (_samples.TryPeek(out var old) && old.AtSeconds < now - 60) _samples.Dequeue();
            var samples = _samples.ToArray();
            var replies = samples.Select(sample => sample.Milliseconds).OfType<int>().ToArray();
            PingChart.SetSamples(samples, now);
            CurrentPing.Text = latency?.ToString() ?? "—";
            MinPing.Text = replies.Length > 0 ? $"{replies.Min()} мс" : "—";
            MaxPing.Text = replies.Length > 0 ? $"{replies.Max()} мс" : "—";
            Loss.Text = ((samples.Length - replies.Length) / (double)samples.Length).ToString("P0");
        }
        catch (Exception ex)
        {
            ServiceDebugLog.Write("dashboard", ex.Message);
        }
        finally { _sampling = false; }
    }

    private void RenderCards(IEnumerable<DashboardResult> results)
    {
        var fill = (Brush)FindResource("BrushSurface");
        var edge = (Brush)FindResource("BrushBorder");
        Cards.ItemsSource = results.Select((result, index) =>
        {
            var tint = Accents[index];
            var status = result.Tone switch
            {
                ProbeTone.Good => ThemeService.Rgb(104, 221, 175),
                ProbeTone.Warning => ThemeService.Rgb(242, 183, 107),
                _ => ThemeService.Rgb(169, 155, 247)
            };
            if (ThemeService.IsLight)
            {
                tint = Darken(tint);
                status = Darken(status);
            }
            return new Card(result.Name, Geometry.Parse(Icons[index]), new SolidColorBrush(tint),
                new SolidColorBrush(Color.FromArgb(42, tint.R, tint.G, tint.B)),
                result.Status, result.Note, result.Route, result.Milliseconds is int value ? $"{value} мс" : "—",
                new SolidColorBrush(status), fill, edge);
        }).ToArray();
    }

    private static Color Darken(Color color) => Color.FromRgb((byte)(color.R * .57), (byte)(color.G * .57), (byte)(color.B * .57));

    private sealed record Card(string Name, Geometry Icon, Brush IconColor, Brush IconFill, string Status,
        string Note, string Route, string Latency, Brush StatusColor, Brush PanelFill, Brush PanelEdge);
}
