using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace NetFix.Services;

internal sealed record ImprovementDraft(string Title = "", string Description = "", byte[]? Screenshot = null)
{
    internal const int TitleLimit = 120;
    internal const int DescriptionLimit = 6000;
    internal const int ScreenshotLimit = 12 * 1024 * 1024;
    private static string DraftPath => Path.Combine(ProFixPaths.Data, "feedback", "draft.json");

    internal bool HasText => !string.IsNullOrWhiteSpace(Title) && !string.IsNullOrWhiteSpace(Description);

    internal static ImprovementDraft Load()
    {
        var file = new FileInfo(DraftPath);
        if (!file.Exists) return new();
        if (file.Length > ScreenshotLimit * 2L) throw new InvalidDataException("Черновик слишком большой.");
        using var stream = file.OpenRead();
        var draft = JsonSerializer.Deserialize<ImprovementDraft>(stream);
        return draft is null ? new() : draft with
        {
            Title = Limit(draft.Title, TitleLimit),
            Description = Limit(draft.Description, DescriptionLimit),
            Screenshot = draft.Screenshot is { Length: > 0 and <= ScreenshotLimit } ? draft.Screenshot : null
        };
    }

    internal void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(DraftPath)!);
        WriteAtomically(DraftPath, stream => JsonSerializer.Serialize(stream, this));
    }

    internal string ToMarkdown(bool embedScreenshot)
    {
        var heading = Title.Trim().ReplaceLineEndings(" ");
        var body = new StringBuilder()
            .Append("# ").AppendLine(heading).AppendLine()
            .AppendLine(Description.Trim()).AppendLine()
            .Append("Версия ProFix ").AppendLine(AppVersion.Display);
        if (embedScreenshot && Screenshot is not null)
            body.AppendLine().AppendLine("![Скриншот](screenshot.png)");
        return body.ToString();
    }

    internal void Export(string path)
    {
        if (!HasText) throw new InvalidOperationException("Введите название и описание предложения.");
        WriteAtomically(path, stream =>
        {
            using var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
            using (var text = new StreamWriter(archive.CreateEntry("proposal.md").Open(), new UTF8Encoding(false)))
                text.Write(ToMarkdown(embedScreenshot: true));

            if (Screenshot is not null)
            {
                using var image = archive.CreateEntry("screenshot.png", CompressionLevel.NoCompression).Open();
                image.Write(Screenshot);
            }
        });
    }

    private static string Limit(string? value, int length) =>
        value is null ? "" : value.Length <= length ? value : value[..length];

    private static void WriteAtomically(string path, Action<Stream> write)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                write(stream);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
