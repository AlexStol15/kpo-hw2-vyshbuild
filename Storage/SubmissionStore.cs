using System.Text.Json;

namespace Storage;

public sealed class SubmissionStore
{
    private readonly string _directory;
    private readonly string _metadataPath;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };

    public SubmissionStore(string directory)
    {
        _directory = Path.GetFullPath(directory);
        _metadataPath = Path.Combine(_directory, "submissions.json");
        Directory.CreateDirectory(_directory);
    }

    public async Task<Submission> SaveAsync(
        string student, string assignmentId, IFormFile file, CancellationToken cancellationToken)
    {
        var submission = new Submission(
            Guid.NewGuid(), student, assignmentId, Guid.NewGuid(),
            Path.GetFileName(file.FileName.Replace('\\', '/')), DateTimeOffset.UtcNow);
        var artifactPath = GetArtifactPath(submission.ArtifactId);

        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            var submissions = await LoadAsync(cancellationToken);
            try
            {
                await using (var stream = File.Create(artifactPath))
                    await file.CopyToAsync(stream, cancellationToken);

                submissions.Add(submission);
                var tempPath = _metadataPath + ".tmp";
                await using (var stream = File.Create(tempPath))
                {
                    await JsonSerializer.SerializeAsync(stream, submissions, _jsonOptions, cancellationToken);
                    await stream.FlushAsync(cancellationToken);
                }

                File.Move(tempPath, _metadataPath, overwrite: true);
            }
            catch
            {
                File.Delete(artifactPath);
                throw;
            }

            return submission;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public string GetArtifactPath(Guid artifactId) => Path.Combine(_directory, artifactId + ".zip");

    private async Task<List<Submission>> LoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = File.OpenRead(_metadataPath);
            var submissions = await JsonSerializer.DeserializeAsync<List<Submission>>(
                stream, _jsonOptions, cancellationToken);
            if (submissions is null || submissions.Any(submission => submission is null))
                throw new JsonException("Expected a list of submissions.");

            return submissions;
        }
        catch (FileNotFoundException)
        {
            return [];
        }
        catch (JsonException exception)
        {
            throw new IOException("Saved submissions.json is invalid. Repair it before saving more submissions.", exception);
        }
    }
}

