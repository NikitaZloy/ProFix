using NetFix.Services;
using System.Diagnostics;
using System.Text.Json;

void Check(bool ok, string message)
{
    if (!ok) throw new Exception(message);
    Console.WriteLine("PASS " + message);
}
var current = new Version("1.0.0");
string Feed(string tag = "v1.0.1", bool draft = false, bool prerelease = false, long sig = 64, long size = 123) =>
    JsonSerializer.Serialize(new { tag_name = tag, draft, prerelease, body = "Релиз", assets = new[] {
        new {name = "ProFix.exe", size, state = "uploaded"},
        new {name = "ProFix.exe.sig", size = sig, state = "uploaded"} } });
Check(UpdateService.Configured && UpdateService.ReleasesUrl == "https://github.com/NikitaZloy/ProFix/releases/latest", "release repository");
Check(UpdateService.NewerRelease(Feed(), current)?.Version == new Version("1.0.1"), "new stable version");
Check(UpdateService.VersionFromReleaseLocation(new Uri("/NikitaZloy/ProFix/releases/tag/v1.0.3", UriKind.Relative))
    == new Version("1.0.3"), "stable tag from GitHub release page");
foreach (string location in new[] {
    "https://example.com/NikitaZloy/ProFix/releases/tag/v1.0.3",
    "https://github.com/NikitaZloy/Other/releases/tag/v1.0.3",
    "http://github.com/NikitaZloy/ProFix/releases/tag/v1.0.3",
    "https://github.com/NikitaZloy/ProFix/releases/tag/v1.0.3-beta"
})
    Check(UpdateService.VersionFromReleaseLocation(new Uri(location)) is null, $"unexpected release location rejected: {location}");
foreach (string feed in new[] {Feed("v1.0.0"), Feed("v0.9.9"), Feed("v1.2.3-beta"), Feed("v1.0.0.1"),
    Feed(draft:true), Feed(prerelease:true), Feed(sig:0), Feed(size:0), Feed(size:UpdateService.MaxBytes+1), Feed().Replace(".sig",".bad")})
    if (UpdateService.NewerRelease(feed,current) != null) throw new Exception("Unsafe release accepted");
Console.WriteLine("PASS skipped old, partial, excessive, draft and prerelease builds");
var dir = Directory.CreateTempSubdirectory("ProFix-test-");
try
{
    var app = Path.Combine(dir.FullName,"ProFix.exe");
    var next = app+".new";
    var bak = app+".bak";
    var settings = Path.Combine(dir.FullName,"settings.json");
    File.WriteAllText(settings,"test"); File.WriteAllText(app,"first"); File.WriteAllText(next,"second");
    ReleaseInstaller.ReplaceAndCheck(next, app, bak, () => true);
    Check(File.ReadAllText(app) == "second" && File.ReadAllText(bak) == "first", "replacement and backup");
    File.WriteAllText(next,"third");
    try { ReleaseInstaller.ReplaceAndCheck(next, app, bak, () => false); throw new Exception("No rollback"); }
    catch (IOException) { }
    Check(File.ReadAllText(app)=="second" && File.ReadAllText(settings)=="test", "rollback after failed startup and untouched settings");
}
finally { dir.Delete(true); }
if (args is ["--live-xray"])
{
    System.Net.Http.HttpClient.DefaultProxy = new System.Net.WebProxy();
    var release = await UpdateService.CheckAsync();
    Check(release?.ViaLocalXray == true && release.Version > current, "live check falls back to running Xray with system proxy disabled");
}
else if (args.Length != 0)
{
    byte[] sig = File.ReadAllBytes(args[0]+".sig");
    using var file = File.OpenRead(args[0]);
    UpdateService.Verify(file, sig);
    Console.WriteLine("PASS signed release file");
    sig[2] ^= 1;
    file.Position = 0;
    try { UpdateService.Verify(file,sig); throw new Exception("Invalid signature accepted"); }
    catch (InvalidDataException) { Console.WriteLine("PASS corrupt signature rejected"); }
    if (args.Length == 2)
    {
        var binaryVersion = FileVersionInfo.GetVersionInfo(args[0]);
        var expected = new Version(binaryVersion.FileMajorPart, binaryVersion.FileMinorPart, binaryVersion.FileBuildPart);
        var installed = expected > current ? current : new Version("0.9.9");
        var release = UpdateService.NewerRelease(File.ReadAllText(args[1]), installed);
        Check(release?.Size == file.Length && release.Version == expected, "published release visible to older versions");
    }
}
namespace NetFix.Services { internal static class ServiceDebugLog { public static void Write(string area,string text) => Console.WriteLine(text); } }
