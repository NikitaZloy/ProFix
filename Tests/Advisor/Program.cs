using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NetFix.Models;
using NetFix.Services;
using NetFix.Views;

internal static class Program
{
    static void Check(bool ok, string description)
    {
        if (!ok) throw new Exception(description);
        Console.WriteLine("PASS " + description);
    }

    [STAThread]
    static void Main(string[] args)
    {
        var temp = Directory.CreateTempSubdirectory("ProFix-advisor-");
        try { Verify(temp.FullName, args).GetAwaiter().GetResult(); }
        finally { temp.Delete(true); }
        if (args.Contains("--ui")) Screens(args.Contains("--light") ? ThemeService.Light : ThemeService.Dark, args.Contains("--live"));
    }

    static async Task Verify(string dir, string[] args)
    {
        Check(NetworkAdvisor.Detect("дс пингует") == NetworkGoal.Discord &&
            NetworkAdvisor.Detect("ютуб не грузит") == NetworkGoal.YouTube &&
            NetworkAdvisor.Detect("Не работает Spotify") == NetworkGoal.Spotify &&
            NetworkAdvisor.Detect("телега") == NetworkGoal.Telegram &&
            NetworkAdvisor.Detect("ChatGPT") == NetworkGoal.Codex &&
            NetworkAdvisor.Detect("дс и ютуб") == NetworkGoal.General &&
            NetworkAdvisor.Detect("сочини песню") == null, "service matching and off-topic rejection");
        Check(NetworkAdvisor.Classify(200) == Reach.Ok && NetworkAdvisor.Classify(301) == Reach.Redirect &&
            NetworkAdvisor.Classify(403) == Reach.Restricted && NetworkAdvisor.Classify(429) == Reach.Busy &&
            NetworkAdvisor.Classify(503) == Reach.ServerError, "HTTP error categories");
        var ok = new ProbeReading("Microsoft", Reach.Ok, 200, 65);
        var timeout = new ProbeReading("Discord", Reach.Timeout, null, 6000);
        var report = new NetworkReport(NetworkGoal.Discord, true, true, true, [67,61,-1,180], [ok,ok], [timeout]);
        Check(report.CanCustomize && report.Advice().Contains("задержки"), "latency and timeout diagnosis");
        Check(!(report with { Baseline = [timeout] }).CanCustomize && !(report with { Dns = false }).CanCustomize &&
            new[]{Reach.Restricted, Reach.Busy, Reach.Dns, Reach.ServerError, Reach.Tls}.All(r =>
                !(report with { Services = [ok, timeout with {State = r}] }).CanCustomize), "no changes on access, DNS, TLS or broader outages");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        try { await NetworkAdvisor.CheckAsync(report.Goal, true, cts.Token); throw new Exception("Cancellation failed"); }
        catch (OperationCanceledException) { Console.WriteLine("PASS cancellation"); }
        using var mock = new HttpClient(new FakeApi());
        Check(await AdvisorExplanation.RequestAsync(report, "test-placeholder", default, mock) == "Проверка", "GPT response parsing");
        Directory.CreateDirectory(Path.Combine(dir,"lists"));
        string cacheFile = Path.Combine(dir, "cache.json");
        var config = new ZapretConfig { Name = "general (ALT).bat", IsValid = true, AveragePing = 56 };
        config.Tests["Discord"] = new() { ServiceName = "Discord", HttpStatus = "OK", Tls13Status = "OK" };
        var cache = new ZapretConfigCache { CurrentConfig = "general.bat", ValidConfigs = [config] };
        File.WriteAllText(cacheFile, JsonSerializer.Serialize(cache));
        const string fixture = "fixture --hostlist=\"%LISTS%list-general-user.txt\"";
        foreach (var name in new[] {cache.CurrentConfig, config.Name}) File.WriteAllText(Path.Combine(dir,name),fixture);
        var plan = AdvisorProfile.Plan(report,dir,cache)!;
        Check(plan.Measured && plan.Template == config.Name && plan.Domains.Contains("discord.com"), "successful target test given priority");
        plan.Register(dir, cacheFile);
        plan.Register(dir, cacheFile);
        var after = AdvisorProfile.ReadCache(cacheFile);
        Check(after.CurrentConfig == cache.CurrentConfig && after.PartialConfigs.Count == 1 && after.FavoriteConfigs.Count == 1 &&
            !after.PartialConfigs[0].IsValid && after.PartialConfigs[0].Tests.Count == 0 &&
            File.ReadAllText(Path.Combine(dir,config.Name)) == fixture &&
            File.ReadAllText(Path.Combine(dir,plan.FileName)).Contains(plan.ListName), "idempotent registration, active strategy and original unchanged");
        var edited = Path.Combine(dir, plan.FileName);
        File.WriteAllText(edited,"modified");
        try { plan.Register(dir,cacheFile); throw new Exception("Unexpected overwrite"); }
        catch (IOException) { Check(File.ReadAllText(edited) == "modified","modified file protected"); }
        cache.CurrentConfig = @"..\untrusted.bat";
        config.Name = "mod_external.bat";
        Check(AdvisorProfile.Plan(report,dir,cache)?.Template == "general.bat", "reject external paths and mods");
        for (int i=0; i<args.Length-1; i++)
            if (args[i] == "--templates")
                foreach (var root in new[]{args[i+1], Path.Combine(args[i+1], "v2")})
                {
                    var p = AdvisorProfile.Plan(report, root, null);
                    Check(p is { Measured:false } && Encoding.Latin1.GetString(p.Strategy).Contains(p.ListName), "read-only installed template " + Path.GetFileName(root));
                }
        Benchmark();
        if (args.Contains("--live") && !args.Contains("--ui"))
        {
            var live = await NetworkAdvisor.CheckAsync(NetworkGoal.General, DiagnosticsEngine.CheckAppStatus().ZapretRunning, default);
            Check(live.Services.Length == 5 && live.Baseline.Length == 2 && live.Pings.Length == 4, "live report complete");
            Console.WriteLine(live.Measurements());
        }
    }

    static void Benchmark()
    {
        var folder = Directory.CreateDirectory(ProFixPaths.Data);
        var file = Path.Combine(folder.FullName, ZapretPaths.ConfigCacheFileName(ZapretPaths.Active));
        using (var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write))
            JsonSerializer.Serialize(stream, new ZapretConfigCache { CurrentConfig = "general.bat",
                ValidConfigs = Enumerable.Range(1,30).Select(i => new ZapretConfig { Name = $"general (ALT{i}).bat",
                    Tests = Enumerable.Range(1,10).ToDictionary(j=> j.ToString(), j=>new ServiceTestResult { ServiceName = "Discord", Ping = i+j }) }).ToList() });
        try
        {
            var label = ZapretConfigService.ReadLabel(null);
            static (long bytes, double ms) Time(Action f)
            {
                f();
                var watch = Stopwatch.StartNew();
                long start = GC.GetAllocatedBytesForCurrentThread();
                for(int i=0;i<60;i++) f();
                return (GC.GetAllocatedBytesForCurrentThread()-start, watch.Elapsed.TotalMilliseconds);
            }
            var before = Time(()=>{ for (int i=0;i<3;i++) ZapretConfigService.LoadCache(); });
            var after = Time(()=>{if (!ReferenceEquals(label,ZapretConfigService.ReadLabel(label))) throw new Exception("miss");});
            Console.WriteLine($"60 stable polls: old {before.bytes} bytes / {before.ms:F1} ms, new {after.bytes} bytes / {after.ms:F1} ms");
            Check(after.bytes < before.bytes/10, "unchanged label avoids repeated parsing");
            File.WriteAllText(file,"{\"CurrentConfig\":\"changed.bat\"}");
            Check(ZapretConfigService.ReadLabel(label).Name == "changed.bat", "file changes invalidate snapshot");
        }
        finally { File.Delete(file); }
    }

    static void Screens(string theme, bool live)
    {
        // Do not invoke ProFix's real startup hooks, service checks or single-instance pipe.
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        foreach (var name in new[] { "NetFixPalette", "NetFixTheme" })
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
                { Source = new Uri($"/ProFix;component/Themes/{name}.xaml", UriKind.Relative) });
        // Off-screen controls do not enter Application.Run(), so install the same
        // dispatcher context that WPF normally supplies during a button click.
        SynchronizationContext.SetSynchronizationContext(
            new System.Windows.Threading.DispatcherSynchronizationContext(app.Dispatcher));
        {
            ThemeService.Apply(theme);
            var view = new NetworkAssistant();
            view.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = view.FindResource("ThinScrollBar");
            var surface = new Border { Background = (Brush)app.FindResource("BrushBackground"), Child = view };
            var size = new Size(880,600);
            void Render(string name)
            {
                surface.Measure(size); surface.Arrange(new Rect(size)); surface.UpdateLayout();
                var target = new RenderTargetBitmap(880,600,96,96,PixelFormats.Pbgra32);
                target.Render(surface);
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(target));
                Directory.CreateDirectory("dist");
                using var output = File.Create($"dist/Advisor-{theme}-{name}.png");
                encoder.Save(output);
            }
            Render("home");
            view.Ask.Text = "напиши стихотворение";
            view.Send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(view.Messages.Children.Count == 2 && view.Actions.Visibility == Visibility.Collapsed, "chat renders and keeps unrelated requests local " + theme);
            Render("chat");
            if (!live) return;
            view.Ask.Text = "YouTube";
            view.Send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            view.Send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var clock = Stopwatch.StartNew();
            while (!view.Ask.IsEnabled && clock.ElapsedMilliseconds < 3000)
            {
                view.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                Thread.Sleep(10);
            }
            Check(view.Ask.IsEnabled && view.Status.Text.Contains("отменена"), "cancellation restores chat controls");
            view.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            view.Ask.Text = "Проверь интернет";
            view.Send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            view.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            clock.Restart();
            while (!view.Ask.IsEnabled && clock.ElapsedMilliseconds < 15000)
            {
                view.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                Thread.Sleep(10);
            }
            Render("result");
            Console.WriteLine($"Chat: {view.Actions.Visibility} {view.Ask.IsEnabled} {view.Messages.Children.Count} {view.Status.Text}");
            Check(view.Actions.Visibility == Visibility.Visible && view.Status.Text.Contains("завершена"), "live chat result");
        }
    }

    private sealed class FakeApi : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token)
        {
            string body = await req.Content!.ReadAsStringAsync(token);
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            Check(req.RequestUri!.AbsoluteUri == "https://api.openai.com/v1/responses" &&
                !root.GetProperty("store").GetBoolean() && root.GetProperty("reasoning").GetProperty("effort").GetString() == "high" &&
                !body.Contains("test-placeholder") && !body.Contains(".bat"), "minimal GPT request, high reasoning, no key in prompt");
            return new HttpResponseMessage(HttpStatusCode.OK) {
                Content = new StringContent("""{"output":[{"type":"reasoning"},{"content":[{"type":"output_text","text":"Проверка"}]}]}""")
            };
        }
    }
}
