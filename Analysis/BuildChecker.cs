using System.IO.Compression;

namespace Analysis;

public sealed class BuildChecker
{
    public CheckResult Check(byte[] content)
    {
        if (content.Length == 0)
            return new CheckResult(false, ["The uploaded file is empty."]);

        try
        {
            using var stream = new MemoryStream(content, writable: false);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
            var hasProject = archive.Entries.Any(entry =>
                entry.Name.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase));
            var hasSource = archive.Entries.Any(entry =>
                entry.Name.EndsWith(".cs", StringComparison.OrdinalIgnoreCase));

            return new CheckResult(hasProject && hasSource,
            [
                "The uploaded file is nonempty.",
                "The archive is a readable ZIP.",
                hasProject ? "A .csproj file was found." : "No .csproj file was found.",
                hasSource ? "A .cs source file was found." : "No .cs source file was found."
            ]);
        }
        catch (InvalidDataException)
        {
            return new CheckResult(false, ["The file is nonempty but is not a readable ZIP archive."]);
        }
    }
}

