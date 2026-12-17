using System.Net.Http.Json;
using System.Text.Json;

namespace NotificationService.IntegrationTests.Api;

/// <summary>Sends GraphQL requests as a given caller, using the development authentication headers (Auth:Disabled).</summary>
internal sealed class GraphQLClient(HttpClient http, Guid? tenantId, Guid? customerId, Guid? userId, string? permissions)
{
    public async Task<GraphQLResult> SendAsync(string query, object? variables = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/graphql")
        {
            Content = JsonContent.Create(new { query, variables }),
        };

        if (tenantId is not null)
        {
            request.Headers.Add("X-Tenant-Id", tenantId.ToString());
        }

        if (customerId is not null)
        {
            request.Headers.Add("X-Customer-Id", customerId.ToString());
        }

        if (userId is not null)
        {
            request.Headers.Add("X-User-Id", userId.ToString());
        }

        if (permissions is not null)
        {
            request.Headers.Add("X-Permissions", permissions);
        }

        using var response = await http.SendAsync(request);
        return new GraphQLResult(JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone());
    }
}

internal sealed record GraphQLResult(JsonElement Root)
{
    public JsonElement Data(string field) =>
        !HasErrors && Root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object
            ? data.GetProperty(field)
            : throw new InvalidOperationException("No data: " + Root);

    public bool HasErrors => Root.TryGetProperty("errors", out var e) && e.GetArrayLength() > 0;

    public string? ErrorCode => Extension("code");

    /// <summary>The domain or conflict reason, e.g. notification.not_retryable.</summary>
    public string? Reason => Extension("reason");

    public string? Extension(string name) =>
        Root.TryGetProperty("errors", out var errors) && errors.GetArrayLength() > 0
        && errors[0].TryGetProperty("extensions", out var ext) && ext.TryGetProperty(name, out var value)
            ? value.ToString()
            : null;

    public override string ToString() => Root.ToString();
}
