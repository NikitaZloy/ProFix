using System.IO;

namespace NetFix.Services;

internal static class PersonalProfile
{
    internal static void AddStrategy(string root)
    {
        string folder = Path.Combine(ProFixPaths.Engine, "zapret");
        if (!Directory.Exists(folder) || !File.Exists(Path.Combine(root, "bin", "winws2.exe")) ||
            !File.Exists(Path.Combine(root, "lua", "zapret-antidpi.lua"))) return;
        foreach (string source in Directory.EnumerateFiles(folder, "general (*).bat"))
        {
            string destination = Path.Combine(root, Path.GetFileName(source));
            if (!File.Exists(destination)) File.Copy(source, destination);
        }
    }
}
