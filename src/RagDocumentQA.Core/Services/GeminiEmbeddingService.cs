using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace RagDocumentQA.Core.Services;

public class GeminiEmbeddingService : IEmbeddingService
{
    private readonly HttpClient _httpClient;
    private readonly string _apiKey;
    private readonly string _modelName;

    public GeminiEmbeddingService(HttpClient httpClient, IConfiguration configuration)
    {
        _httpClient = httpClient;
        _apiKey = configuration["Gemini:ApiKey"] 
                  ?? Environment.GetEnvironmentVariable("GEMINI_API_KEY") 
                  ?? string.Empty;
        _modelName = configuration["Gemini:EmbeddingModel"] ?? "text-embedding-004";
    }

    public async Task<float[]> GetEmbeddingAsync(string text)
    {
        EnsureApiKeyConfigured();

        if (string.IsNullOrWhiteSpace(text))
        {
            return Array.Empty<float>();
        }

        var url = $"https://generativelanguage.googleapis.com/v1beta/models/{_modelName}:embedContent?key={_apiKey}";

        var requestPayload = new
        {
            content = new
            {
                parts = new[]
                {
                    new { text }
                }
            }
        };

        var jsonContent = new StringContent(JsonSerializer.Serialize(requestPayload), Encoding.UTF8, "application/json");

        HttpResponseMessage? response = null;
        int maxRetries = 3;
        int delayMs = 1000;

        for (int attempt = 1; attempt <= maxRetries; attempt++)
        {
            try
            {
                response = await _httpClient.PostAsync(url, jsonContent);
                if (response.IsSuccessStatusCode)
                {
                    break;
                }

                if ((int)response.StatusCode == 429 || (int)response.StatusCode >= 500)
                {
                    if (attempt == maxRetries) break;
                    await Task.Delay(delayMs);
                    delayMs *= 2;
                    jsonContent = new StringContent(JsonSerializer.Serialize(requestPayload), Encoding.UTF8, "application/json");
                    continue;
                }

                var errorText = await response.Content.ReadAsStringAsync();
                throw new HttpRequestException($"Gemini Embedding API call failed (HTTP {response.StatusCode}): {errorText}");
            }
            catch (Exception ex) when (ex is not InvalidOperationException && ex is not HttpRequestException && attempt < maxRetries)
            {
                await Task.Delay(delayMs);
                delayMs *= 2;
                jsonContent = new StringContent(JsonSerializer.Serialize(requestPayload), Encoding.UTF8, "application/json");
            }
        }

        if (response == null || !response.IsSuccessStatusCode)
        {
            if (response?.StatusCode == HttpStatusCode.TooManyRequests)
            {
                throw new InvalidOperationException("Gemini API rate limit exceeded (HTTP 429). Please wait a minute before trying again.");
            }

            var errBody = response != null ? await response.Content.ReadAsStringAsync() : "No response";
            throw new HttpRequestException($"Gemini Embedding API error after retries: {errBody}");
        }

        var jsonResponse = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(jsonResponse);

        if (doc.RootElement.TryGetProperty("embedding", out var embeddingProp) &&
            embeddingProp.TryGetProperty("values", out var valuesProp))
        {
            var floats = new List<float>();
            foreach (var val in valuesProp.EnumerateArray())
            {
                floats.Add(val.GetSingle());
            }
            return floats.ToArray();
        }

        throw new InvalidOperationException("Gemini Embedding API returned unexpected JSON structure.");
    }

    public async Task<List<float[]>> GetEmbeddingsAsync(List<string> texts)
    {
        var results = new List<float[]>();
        foreach (var text in texts)
        {
            var embedding = await GetEmbeddingAsync(text);
            results.Add(embedding);
        }
        return results;
    }

    private void EnsureApiKeyConfigured()
    {
        if (string.IsNullOrWhiteSpace(_apiKey) || _apiKey.Contains("YOUR_GEMINI_API_KEY"))
        {
            throw new InvalidOperationException("Gemini API Key is missing or unconfigured. Please set 'Gemini:ApiKey' in appsettings.Development.json or the GEMINI_API_KEY environment variable.");
        }
    }
}
