using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace NetFix.Services;

internal static class ReleaseInstaller
{
    private static string Target => Path.Combine(AppContext.BaseDirectory, "ProFix.exe");
    private static string EventName(Guid id) => @"Local\ProFix-Ready-" + id.ToString("N");

    internal static void Start(string staged, byte[] signature, Version expected, CancellationToken token)
    {
        if (!string.Equals(Environment.ProcessPath, Target, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Для обновления запустите установленный ProFix.exe.");
        using var locked = File.Open(staged, FileMode.Open, FileAccess.Read, FileShare.Read);
        UpdateService.Verify(locked, signature);
        var info = FileVersionInfo.GetVersionInfo(staged);
        if (info.FileVersion != expected + ".0" || info.OriginalFilename != "ProFix.dll")
            throw new InvalidDataException("Версия файла не совпала с релизом.");
        token.ThrowIfCancellationRequested();
        using var worker = Process.Start(new ProcessStartInfo(staged)
        {
            UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory,
            ArgumentList = { "--apply-release", Environment.ProcessId.ToString(), Convert.ToBase64String(signature) }
        }) ?? throw new IOException("Не удалось запустить обновление.");
    }

    internal static void SignalReady(string[] args)
    {
        if (args.Length != 2 || !Guid.TryParseExact(args[1], "N", out var id)) return;
        try { using var ready = EventWaitHandle.OpenExisting(EventName(id)); ready.Set(); }
        catch (WaitHandleCannotBeOpenedException) { }
    }

    private static Process Launch(Guid id) => Process.Start(new ProcessStartInfo(Target)
    {
        UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory,
        ArgumentList = { "--restarted", id.ToString("N") }
    }) ?? throw new IOException("Не удалось открыть ProFix.");

    internal static void ReplaceAndCheck(string candidate, string target, string backup, Func<bool> startAndCheck)
    {
        File.Replace(candidate, target, backup);
        try
        {
            if (!startAndCheck()) throw new IOException("Обновлённое приложение закрылось при запуске.");
        }
        catch
        {
            File.Replace(backup, target, null);
            throw;
        }
    }

    // Run from the signed staging executable. No caller-supplied paths or shell commands.
    internal static int Apply(string[] args)
    {
        string? self = Environment.ProcessPath;
        if (args.Length != 3 || !int.TryParse(args[1], out int pid) || self == null ||
            !Regex.IsMatch(Path.GetFileName(self), @"\AProFix-[0-9a-f]{32}\.next\.exe\z")) return 2;
        Guid id = Guid.NewGuid();
        var copy = Target + "." + id.ToString("N") + ".new";
        var backup = Target + "." + id.ToString("N") + ".bak";
        bool restart = false, created = false;
        try
        {
            using var source = File.OpenRead(self);
            var signature = Convert.FromBase64String(args[2]);
            UpdateService.Verify(source, signature);
            var old = FileVersionInfo.GetVersionInfo(Target);
            if (old.OriginalFilename != "ProFix.dll" || !Version.TryParse(old.FileVersion, out var previous) ||
                previous >= Version.Parse(AppVersion.Current + ".0")) return 2;
            try
            {
                using var parent = Process.GetProcessById(pid);
                if (!parent.HasExited && (!string.Equals(parent.MainModule?.FileName, Target,
                    StringComparison.OrdinalIgnoreCase) || !parent.WaitForExit(30000))) return 3;
            }
            catch (ArgumentException) { /* Already exited. */ }
            catch (InvalidOperationException) when (!Process.GetProcessesByName("ProFix").Any()) { }
            restart = true;
            source.Position = 0;
            using (var output = new FileStream(copy, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                created = true;
                source.CopyTo(output);
                output.Flush(true);
                output.Position = 0;
                UpdateService.Verify(output, signature);
            }
            using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, EventName(id));
            ReplaceAndCheck(copy, Target, backup, () =>
            {
                using var app = Launch(id);
                for (int i = 0; i < 180; i++)
                {
                    if (ready.WaitOne(250)) return true;
                    if (app.HasExited) return false;
                }
                // Never terminate a slow application or replace its mapped executable.
                return !app.HasExited;
            });
            restart = false;
            return 0;
        }
        catch (Exception ex)
        {
            try { ServiceDebugLog.Write("update", ex.Message); } catch { }
            if (restart) try { using var restored = Launch(Guid.Empty); } catch { }
            return 1;
        }
        finally
        {
            if (created) try { File.Delete(copy); } catch { }
        }
    }

    internal static void Cleanup()
    {
        try
        {
            foreach (var path in Directory.EnumerateFiles(AppContext.BaseDirectory, "ProFix-*.next.exe"))
                if (Regex.IsMatch(Path.GetFileName(path), @"\AProFix-[0-9a-f]{32}\.next\.exe\z") &&
                    File.GetLastWriteTimeUtc(path) < DateTime.UtcNow.AddHours(-1))
                    try { File.Delete(path); } catch { }
        }
        catch { }
    }
}
