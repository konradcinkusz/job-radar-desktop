using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kariera.Contracts;

namespace Kariera.Proxy;

public sealed record UpstreamResult(string Text, TokenUsage Usage, string RequestId);

public sealed class UpstreamException(string message) : Exception(message);

/// <summary>Calls the Anthropic Messages API. Request and response content is never logged or stored.</summary>
public sealed class AnthropicClient(HttpClient http, ProxyOptions options)
{
    public async Task<UpstreamResult> CompleteAsync(string model, int maxTokens, StepRequest req, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["model"] = model,
            ["max_tokens"] = maxTokens,
            ["system"] = req.System,
            ["messages"] = new JsonArray(req.Messages.Select(m => (JsonNode)new JsonObject { ["role"] = m.Role, ["content"] = m.Content }).ToArray()),
        };
        using var msg = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(options.AnthropicBaseUrl.TrimEnd('/') + "/"), "v1/messages"))
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        msg.Headers.TryAddWithoutValidation("x-api-key", options.AnthropicApiKey);
        msg.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
        try
        {
            using var res = await http.SendAsync(msg, ct);
            if (!res.IsSuccessStatusCode) throw new UpstreamException($"upstream status {(int)res.StatusCode}");
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
            var root = doc.RootElement;
            var text = string.Concat(root.GetProperty("content").EnumerateArray()
                .Where(b => b.TryGetProperty("type", out var t) && t.GetString() == "text")
                .Select(b => b.GetProperty("text").GetString()));
            var u = root.GetProperty("usage");
            return new UpstreamResult(text,
                new TokenUsage(u.GetProperty("input_tokens").GetInt32(), u.GetProperty("output_tokens").GetInt32()),
                root.TryGetProperty("id", out var id) ? id.GetString() ?? "" : "");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new UpstreamException("upstream failure");
        }
    }
}
