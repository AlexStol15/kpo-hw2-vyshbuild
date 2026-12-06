using System.Text.Json;

namespace Analysis;

public sealed class ReportStore
{
    private readonly string _path;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };

    public ReportStore(string directory)
    {
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, "reports.json");
    }

    public async Task SaveAsync(BuildReport report, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var reports = await LoadAsync(cancellationToken);
            reports.RemoveAll(existing => existing.SubmissionId == report.SubmissionId);
            reports.Add(report);

            var tempPath = _path + ".tmp";
            await using (var stream = File.Create(tempPath))
            {
                await JsonSerializer.SerializeAsync(stream, reports, _jsonOptions, cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }

            File.Move(tempPath, _path, overwrite: true);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<List<BuildReport>> ReadAsync(CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            return await LoadAsync(cancellationToken);
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<List<BuildReport>> LoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = File.OpenRead(_path);
            var reports = await JsonSerializer.DeserializeAsync<List<BuildReport>>(
                stream, _jsonOptions, cancellationToken);
            if (reports is null || reports.Any(report => report is null))
                throw new JsonException("Expected a list of reports.");

            return reports;
        }
        catch (FileNotFoundException)
        {
            return [];
        }
        catch (JsonException exception)
        {
            throw new IOException("Saved reports.json is invalid. Repair it before saving more reports.", exception);
        }
    }
}

