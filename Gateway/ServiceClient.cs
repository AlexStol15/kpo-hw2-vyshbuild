using System.Net;
using System.Text.Json;

namespace Gateway;

public sealed class ServiceClient(IHttpClientFactory clients)
{
    public async Task<JsonElement> SendAsync(
        string service, HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            using var client = clients.CreateClient(service);
            using var response = await client.SendAsync(request, cancellationToken);

            if (response.StatusCode == HttpStatusCode.NotFound)
                throw new ServiceException(404, "The requested report or artifact was not found.");
            if (response.StatusCode == HttpStatusCode.BadRequest)
                throw new ServiceException(400, $"{service} rejected the request.");
            if (response.StatusCode == HttpStatusCode.GatewayTimeout)
                throw new ServiceException(504, $"{service} timed out while calling another service.");
            if (!response.IsSuccessStatusCode)
                throw new ServiceException(503, $"{service} could not complete the request.");

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            return document.RootElement.Clone();
        }
        catch (HttpRequestException)
        {
            throw new ServiceException(503, $"{service} is unavailable.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ServiceException(504, $"{service} did not respond before the timeout.");
        }
        catch (JsonException)
        {
            throw new ServiceException(503, $"{service} returned an invalid response.");
        }
    }
}

public sealed class ServiceException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

