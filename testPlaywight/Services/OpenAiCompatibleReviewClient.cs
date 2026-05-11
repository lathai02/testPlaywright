using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace testPlaywight.Services;

public sealed class OpenAiCompatibleReviewClient(HttpClient httpClient, IOptions<AiReviewOptions> options) : IAiReviewClient
{
    public async Task<string> ReviewAsync(PageSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        var cfg = options.Value;

        if (string.IsNullOrWhiteSpace(cfg.Endpoint) || string.IsNullOrWhiteSpace(cfg.ApiKey) || string.IsNullOrWhiteSpace(cfg.Model))
        {
            return "AI review chưa được cấu hình. Hãy cấu hình appsettings: AiReview:Endpoint, AiReview:ApiKey, AiReview:Model.";
        }

        var endpoint = cfg.Endpoint.TrimEnd('/');
        var requestUri = new Uri($"{endpoint}/v1/chat/completions");

        // Keep prompt size bounded.
        var html = snapshot.Html;
        const int maxChars = 12_000;
        if (html.Length > maxChars)
        {
            html = html[..maxChars];
        }

        var payload = new
        {
            model = cfg.Model,
            temperature = 0.2,
            messages = new object[]
            {
                new { role = "system", content = "You are a senior front-end/UI reviewer. Return concise bullet points: issues, why they matter, and suggested fixes." },
                new { role = "user", content = $"URL: {snapshot.Url}\n\nHTML (truncated):\n{html}" }
            }
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, requestUri);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.ApiKey);
        req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        using var resp = await httpClient.SendAsync(req, cancellationToken);
        var body = await resp.Content.ReadAsStringAsync(cancellationToken);

        if (!resp.IsSuccessStatusCode)
        {
            return $"AI API error ({(int)resp.StatusCode}): {body}";
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            var content = doc.RootElement
                .GetProperty("choices")[0]
                .GetProperty("message")
                .GetProperty("content")
                .GetString();

            return content ?? body;
        }
        catch
        {
            return body;
        }
    }
}
