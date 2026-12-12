using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace ProFix.Setup;

internal sealed record InstallRequest(string Destination, bool DesktopShortcut, bool StartShortcut);
internal sealed record InstallProgress(double Percentage, string Message);

internal static class InstallerEngine
{
    private const string PayloadName = "ProFix.Setup.Payload.zip";
    private const string Marker = ".profix-install";
    private const string XrayConfig = "engine/xray/xray-local.json";
    private const string RegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\ProFix";
    private const uint QueryLimitedInformation = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, StringBuilder path, ref int length);
    internal static string DefaultDestination => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "ProFix");

    internal static string VerifyPayload()
    {
        using var payload = OpenPayload();
        var files = payload.Entries.Where(entry => entry.Name.Length > 0).ToArray();
        string[] required = ["ProFix.exe", "LICENSE", "NOTICE", "engine/xray/xraycore.exe",
            "engine/telegram/TgWsProxy.exe", "data/zapret/bin/winws.exe", "data/zapret/v2/bin/winws2.exe",
            "data/zapret/v2/general.bat", "data/zapret/v2/general (SIMPLE FAKE).bat", "engine/Launch-Personal-Codex.cmd", "engine/Open-Codex-Desktop-via-Xray.cmd",
            "engine/Start-OpenAI-Proxy.cmd", "Uninstall-ProFix.cmd", "Uninstall-ProFix.ps1"];
        foreach (string file in required)
            if (payload.GetEntry(file) is null) throw new InvalidDataException($"В комплекте отсутствует {file}.");
        if (files.Any(entry => entry.Name.Equals("xray-local.json", StringComparison.OrdinalIgnoreCase) ||
            entry.FullName.Contains("T2 4G", StringComparison.OrdinalIgnoreCase) ||
            entry.FullName.StartsWith("engine/zapret/", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("В комплект попали личные настройки.");
        using var config = payload.GetEntry("data/zapret_configs_v2.json")!.Open();
        using var json = JsonDocument.Parse(config);
        if (json.RootElement.GetProperty("CurrentConfig").GetString() != "general.bat")
            throw new InvalidDataException("Не задана стандартная стратегия.");
        return $"{files.Length} files; {files.Sum(file => file.Length)} bytes; all required components present; general.bat selected; personal profiles absent.";
    }

    internal static string Install(InstallRequest request, IProgress<InstallProgress> progress, bool register = true)
    {
        string destination = ValidateDestination(request.Destination);
        string parent = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(parent);
        string operation = Guid.NewGuid().ToString("N");
        string stage = Path.Combine(parent, ".profix-stage-" + operation);
        string rollback = Path.Combine(parent, ".profix-rollback-" + operation);
        Directory.CreateDirectory(stage);
        var committed = new List<(string Target, string? Backup)>();

        try
        {
            progress.Report(new(6, "Проверяю комплект приложения…"));
            using (var payload = OpenPayload())
            {
                var files = payload.Entries.Where(entry => entry.Name.Length > 0).ToArray();
                long totalBytes = files.Sum(file => file.Length);
                long currentBytes = 0;
                foreach (var item in files)
                {
                    string path = ChildPath(stage, item.FullName);
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    item.ExtractToFile(path);
                    currentBytes += item.Length;
                    progress.Report(new(10 + 64 * currentBytes / Math.Max(1L, totalBytes), "Распаковываю ProFix и сетевые компоненты…"));
                }
            }

            MakeSettings(stage, destination);
            File.WriteAllText(ChildPath(stage, Marker), "ProFix");
            string[] installedFiles = Directory.EnumerateFiles(stage, "*", SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(stage, file)).ToArray();
            File.WriteAllLines(ChildPath(stage, ".profix-files"), installedFiles.Where(IsApplicationFile));

            progress.Report(new(78, "Сохраняю файлы и настройки ProFix…"));
            Directory.CreateDirectory(destination);
            ValidateDestination(destination);
            foreach (string file in installedFiles.Append(".profix-files"))
            {
                string target = ChildPath(destination, file);
                if (File.Exists(target) && (file.StartsWith("data" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
                    continue;
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                string? previous = null;
                if (File.Exists(target))
                {
                    previous = ChildPath(rollback, file);
                    Directory.CreateDirectory(Path.GetDirectoryName(previous)!);
                    File.Move(target, previous);
                }
                committed.Add((target, previous));
                File.Move(ChildPath(stage, file), target);
            }
        }
        catch
        {
            foreach (var (target, previous) in committed.AsEnumerable().Reverse())
            {
                File.Delete(target);
                if (previous is not null) File.Move(previous, target);
            }
            throw;
        }
        finally
        {
            TryDeleteFolder(stage);
            if (committed.All(item => item.Backup is null || File.Exists(item.Target))) TryDeleteFolder(rollback);
        }

        var warnings = new List<string>();
        if (register)
        {
            progress.Report(new(94, "Настраиваю ярлыки и запись для удаления…"));
            string executable = ChildPath(destination, "ProFix.exe");
            if (request.DesktopShortcut)
                TryRegister(() => SaveShortcut(Environment.SpecialFolder.DesktopDirectory, executable), "ярлык на рабочем столе", warnings);
            if (request.StartShortcut)
                TryRegister(() => SaveShortcut(Environment.SpecialFolder.Programs, executable), "ярлык в меню «Пуск»", warnings);
            TryRegister(() => RegisterUninstall(destination), "запись в списке приложений", warnings);
        }
        progress.Report(new(100, "Установка завершена"));
        return warnings.Count == 0 ? "" : $"Не удалось создать {string.Join(", ", warnings)}.";
    }

    private static ZipArchive OpenPayload() => new(typeof(InstallerEngine).Assembly.GetManifestResourceStream(PayloadName)
        ?? throw new InvalidDataException("В установщике отсутствует пакет ProFix."), ZipArchiveMode.Read);

    private static string ValidateDestination(string candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate) || !Path.IsPathFullyQualified(candidate.Trim()))
            throw new ArgumentException("Укажите полный путь к папке установки.");
        string path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidate.Trim()));
        if (Path.GetPathRoot(path) == path) throw new ArgumentException("Выберите отдельную папку для ProFix.");
        if (!Directory.Exists(path) || !Directory.EnumerateFileSystemEntries(path).Any()) return path;
        if (!File.Exists(ChildPath(path, Marker)) || File.ReadAllText(ChildPath(path, Marker)) != "ProFix")
            throw new IOException("Выберите пустую папку. В указанной папке уже есть файлы.");

        foreach (var process in Process.GetProcessesByName("ProFix"))
        {
            using (process)
            {
                if (process.HasExited) continue;
                string? runningPath = GetRunningPath(process.Id);
                if (runningPath is null && process.HasExited) continue;
                if (runningPath is null || runningPath.Equals(ChildPath(path, "ProFix.exe"), StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Закройте ProFix через трей, затем повторите установку.");
            }
        }
        return path;
    }

    private static string? GetRunningPath(int processId)
    {
        using var handle = OpenProcess(QueryLimitedInformation, false, processId);
        if (handle.IsInvalid) return null;
        var path = new StringBuilder(32768);
        int length = path.Capacity;
        return QueryFullProcessImageName(handle, 0, path, ref length) ? path.ToString() : null;
    }

    private static void MakeSettings(string stage, string destination)
    {
        string path = ChildPath(stage, "data/settings.json");
        var settings = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        settings["zapretPath"] = ChildPath(destination, "data/zapret/v2/service.bat");
        settings["tgWsProxyPath"] = ChildPath(destination, "engine/telegram/TgWsProxy.exe");
        File.WriteAllText(path, settings.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private static string ChildPath(string root, string relative)
    {
        string path = Path.GetFullPath(Path.Combine(root, relative));
        if (!path.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Путь выходит за пределы папки ProFix.");
        return path;
    }

    private static bool IsApplicationFile(string path) =>
        !path.StartsWith("data" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
        !path.Replace('\\', '/').Equals(XrayConfig, StringComparison.OrdinalIgnoreCase);

    private static void TryDeleteFolder(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void TryRegister(Action action, string name, List<string> warnings)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            warnings.Add(name);
        }
    }

    private static void SaveShortcut(Environment.SpecialFolder directory, string executable)
    {
        string folder = Environment.GetFolderPath(directory);
        if (folder.Length == 0) throw new IOException("Папка ярлыков недоступна.");
        string linkPath = Path.Combine(folder, "ProFix.lnk");
        var shortcutType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new IOException("Служба ярлыков недоступна.");
        dynamic shell = Activator.CreateInstance(shortcutType)!;
        dynamic link = shell.CreateShortcut(linkPath);
        if (File.Exists(linkPath) && !string.Equals((string)link.TargetPath, executable, StringComparison.OrdinalIgnoreCase))
            link = shell.CreateShortcut(Path.Combine(folder, "ProFix (установленный).lnk"));
        link.TargetPath = executable;
        link.WorkingDirectory = Path.GetDirectoryName(executable);
        link.IconLocation = executable + ",0";
        link.Description = "ProFix by nikita zloy";
        link.Save();
    }

    private static void RegisterUninstall(string destination)
    {
        using var registration = Registry.CurrentUser.CreateSubKey(RegistryKey);
        registration.SetValue("DisplayVersion", typeof(InstallerEngine).Assembly.GetName().Version!.ToString(3));
        registration.SetValue("DisplayName", "ProFix by nikita zloy");
        registration.SetValue("Publisher", "nikita zloy");
        registration.SetValue("DisplayIcon", ChildPath(destination, "ProFix.exe"));
        registration.SetValue("InstallLocation", destination);
        registration.SetValue("UninstallString", $"\"{ChildPath(destination, "Uninstall-ProFix.cmd")}\"" );
        registration.SetValue("NoModify", 1, RegistryValueKind.DWord);
        registration.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }
}
