using Analysis;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<BuildChecker>();
builder.Services.AddSingleton(new ReportStore(
    builder.Configuration["DataPath"] ?? Path.Combine(builder.Environment.ContentRootPath, "data")));
builder.Services.AddHttpClient("Storage", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["StorageUrl"] ?? "http://localhost:5001");
    client.Timeout = TimeSpan.FromSeconds(builder.Configuration.GetValue("HttpTimeoutSeconds", 10));
});

var app = builder.Build();

app.Use(async (context, next) =>
{
    try
    {
        await next(context);
    }
    catch (BadHttpRequestException exception)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsJsonAsync(new { error = exception.Message });
    }
    catch (HttpRequestException exception)
    {
        app.Logger.LogWarning(exception, "Could not download an artifact from Storage");
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        await context.Response.WriteAsJsonAsync(new { error = "Storage is unavailable while retrieving the artifact." });
    }
    catch (OperationCanceledException) when (!context.RequestAborted.IsCancellationRequested)
    {
        context.Response.StatusCode = StatusCodes.Status504GatewayTimeout;
        await context.Response.WriteAsJsonAsync(new { error = "Storage did not respond before the timeout." });
    }
    catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
    {
    }
    catch (Exception exception)
    {
        app.Logger.LogError(exception, "Analysis request failed");
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await context.Response.WriteAsJsonAsync(new { error = "Analysis could not read or save its reports." });
    }
});

app.MapGet("/health", () => Results.Ok(new { status = "Healthy" }));

app.MapPost("/analyze", async (
    Submission submission, IHttpClientFactory clients, BuildChecker checker,
    ReportStore reports, CancellationToken cancellationToken) =>
{
    if (submission.SubmissionId == Guid.Empty || submission.ArtifactId == Guid.Empty ||
        string.IsNullOrWhiteSpace(submission.Student) || string.IsNullOrWhiteSpace(submission.AssignmentId) ||
        string.IsNullOrWhiteSpace(submission.OriginalFileName) || submission.SubmittedAt == default)
        return Results.BadRequest(new { error = "Complete submission metadata is required." });

    using var client = clients.CreateClient("Storage");
    using var response = await client.GetAsync($"/artifacts/{submission.ArtifactId}", cancellationToken);
    if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        return Results.NotFound(new { error = "Artifact was not found in Storage." });
    if (!response.IsSuccessStatusCode)
        return Results.Json(new { error = "Storage could not return the artifact." }, statusCode: 503);

    var content = await response.Content.ReadAsByteArrayAsync(cancellationToken);
    var result = checker.Check(content);
    var report = new BuildReport(
        submission.SubmissionId, submission.Student, submission.AssignmentId,
        submission.ArtifactId, submission.OriginalFileName, submission.SubmittedAt,
        DateTimeOffset.UtcNow, result.Success ? "Passed" : "Failed", result.Success, result.Details);

    await reports.SaveAsync(report, cancellationToken);
    return Results.Ok(report);
});

app.MapGet("/reports/{submissionId:guid}", async (
    Guid submissionId, ReportStore store, CancellationToken cancellationToken) =>
{
    var reports = await store.ReadAsync(cancellationToken);
    var report = reports.Find(report => report.SubmissionId == submissionId);
    return report is null
        ? Results.NotFound(new { error = "No report exists for this submission." })
        : Results.Ok(report);
});

app.MapGet("/assignments/{id}/reports", async (
    string id, ReportStore store, CancellationToken cancellationToken) =>
{
    var reports = (await store.ReadAsync(cancellationToken))
        .Where(report => report.AssignmentId == id)
        .OrderBy(report => report.SubmittedAt)
        .ToArray();

    return Results.Ok(new
    {
        assignmentId = id,
        summary = new
        {
            total = reports.Length,
            successful = reports.Count(report => report.Success),
            failed = reports.Count(report => !report.Success)
        },
        reports
    });
});

app.Run();

