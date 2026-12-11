using System.IO;

namespace NetFix.Services;

internal static class ProFixPaths
{
    internal static readonly string Data = Path.Combine(AppContext.BaseDirectory, "data");
    internal static readonly string Engine = Path.Combine(AppContext.BaseDirectory, "engine");
    internal const string Attribution = "ProFix by nikita zloy (fork of NetFix by rupleide)";
}
