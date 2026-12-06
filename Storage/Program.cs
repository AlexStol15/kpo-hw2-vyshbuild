using Microsoft.AspNetCore.Http.Features;
using Storage;

const long uploadLimit = 10 * 1024 * 1024;
const long requestLimit = uploadLimit + 1024 * 1024;
var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = null);
builder.Services.Configure<FormOptions>(options => options.MultipartBodyLengthLimit = requestLimit);
builder.Services.AddSingleton(new SubmissionStore(
    builder.Configuration["DataPath"] ?? Path.Combine(builder.Environment.ContentRootPath, "data")));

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
    catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
    {
    }
    catch (Exception exception)
    {
        app.Logger.LogError(exception, "Storage request failed");
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await context.Response.WriteAsJsonAsync(new { error = "Storage could not read or save its data." });
    }
});

app.MapGet("/health", () => Results.Ok(new { status = "Healthy" }));

app.MapPost("/submissions", async (HttpRequest request, SubmissionStore store, CancellationToken cancellationToken) =>
{
    if (request.ContentLength > requestLimit)
        return Results.BadRequest(new { error = "ZIP files must be at most 10 MB." });
    if (!request.HasFormContentType)
        return Results.BadRequest(new { error = "Use multipart/form-data with student, assignmentId, and file." });

    IFormCollection form;
    try
    {
        form = await request.ReadFormAsync(cancellationToken);
    }
    catch (InvalidDataException)
    {
        return Results.BadRequest(new { error = "Invalid multipart request or upload exceeds the 10 MB limit." });
    }

    var student = form["student"].ToString().Trim();
    var assignmentId = form["assignmentId"].ToString().Trim();
    var file = form.Files.GetFile("file");
    if (string.IsNullOrWhiteSpace(student) || string.IsNullOrWhiteSpace(assignmentId) || file is null)
        return Results.BadRequest(new { error = "student, assignmentId, and file are required." });
    if (!file.FileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        return Results.BadRequest(new { error = "The uploaded filename must end with .zip." });
    if (file.Length > uploadLimit)
        return Results.BadRequest(new { error = "ZIP files must be at most 10 MB." });

    var submission = await store.SaveAsync(student, assignmentId, file, cancellationToken);
    return Results.Json(submission, statusCode: StatusCodes.Status201Created);
});

app.MapGet("/artifacts/{id:guid}", (Guid id, SubmissionStore store) =>
{
    var path = store.GetArtifactPath(id);
    return File.Exists(path)
        ? Results.File(path, "application/zip")
        : Results.NotFound(new { error = "Artifact was not found." });
});

app.Run();


