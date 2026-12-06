using Gateway;
using Microsoft.AspNetCore.Http.Features;

const long uploadLimit = 10 * 1024 * 1024;
const long requestLimit = uploadLimit + 1024 * 1024;
var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = null);
builder.Services.Configure<FormOptions>(options => options.MultipartBodyLengthLimit = requestLimit);

var timeout = TimeSpan.FromSeconds(builder.Configuration.GetValue("HttpTimeoutSeconds", 10));
builder.Services.AddHttpClient("Storage", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["StorageUrl"] ?? "http://localhost:5001");
    client.Timeout = timeout;
});
builder.Services.AddHttpClient("Analysis", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["AnalysisUrl"] ?? "http://localhost:5002");
    client.Timeout = timeout;
});
builder.Services.AddSingleton<ServiceClient>();

var app = builder.Build();

app.Use(async (context, next) =>
{
    try
    {
        await next(context);
    }
    catch (ServiceException exception)
    {
        context.Response.StatusCode = exception.StatusCode;
        await context.Response.WriteAsJsonAsync(new
        {
            error = exception.Message,
            submissionId = context.Items["submissionId"]
        });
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
        app.Logger.LogError(exception, "Gateway request failed");
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await context.Response.WriteAsJsonAsync(new
        {
            error = "Gateway could not complete the request.",
            submissionId = context.Items["submissionId"]
        });
    }
});

app.MapGet("/health", () => Results.Ok(new { status = "Healthy" }));

app.MapPost("/submissions", async (HttpContext context, ServiceClient services) =>
{
    var request = context.Request;
    var cancellationToken = context.RequestAborted;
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

    using var multipart = new MultipartFormDataContent();
    multipart.Add(new StringContent(student), "student");
    multipart.Add(new StringContent(assignmentId), "assignmentId");
    await using var stream = file.OpenReadStream();
    multipart.Add(new StreamContent(stream), "file", Path.GetFileName(file.FileName.Replace('\\', '/')));
    using var saveRequest = new HttpRequestMessage(HttpMethod.Post, "/submissions") { Content = multipart };
    var submission = await services.SendAsync("Storage", saveRequest, cancellationToken);
    context.Items["submissionId"] = submission.GetProperty("submissionId").GetGuid();

    using var analyzeRequest = new HttpRequestMessage(HttpMethod.Post, "/analyze")
    {
        Content = JsonContent.Create(submission)
    };
    var report = await services.SendAsync("Analysis", analyzeRequest, cancellationToken);
    return Results.Json(report, statusCode: StatusCodes.Status201Created);
});

app.MapGet("/submissions/{id:guid}/report", async (Guid id, ServiceClient services, CancellationToken cancellationToken) =>
{
    using var request = new HttpRequestMessage(HttpMethod.Get, $"/reports/{id}");
    return Results.Json(await services.SendAsync("Analysis", request, cancellationToken));
});

app.MapGet("/assignments/{id}/reports", async (string id, ServiceClient services, CancellationToken cancellationToken) =>
{
    using var request = new HttpRequestMessage(HttpMethod.Get, $"/assignments/{Uri.EscapeDataString(id)}/reports");
    return Results.Json(await services.SendAsync("Analysis", request, cancellationToken));
});

app.Run();


