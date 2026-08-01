using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using RagDocumentQA.Core.Models;

namespace RagDocumentQA.Core.Services;

public class GeminiChatService : IChatService
{
    private readonly HttpClient _httpClient;
    private readonly IEmbeddingService _embeddingService;
    private readonly IVectorStore _vectorStore;
    private readonly string _apiKey;
    private readonly string _modelName;

    public GeminiChatService(
        HttpClient httpClient,
        IEmbeddingService embeddingService,
        IVectorStore vectorStore,
        IConfiguration configuration)
    {
        _httpClient = httpClient;
        _embeddingService = embeddingService;
        _vectorStore = vectorStore;
        _apiKey = configuration["Gemini:ApiKey"] 
                  ?? Environment.GetEnvironmentVariable("GEMINI_API_KEY") 
                  ?? string.Empty;
        _modelName = configuration["Gemini:ChatModel"] ?? "gemini-1.5-flash";
    }

    public async Task<ChatMessage> AskQuestionAsync(string question, int topK = 3)
    {
        var chatMessage = new ChatMessage
        {
            Question = question,
            Timestamp = DateTime.UtcNow
        };

        if (string.IsNullOrWhiteSpace(question))
        {
            chatMessage.ErrorMessage = "Please provide a valid question.";
            return chatMessage;
        }

        try
        {
            EnsureApiKeyConfigured();

            // 1. Embed question
            var questionEmbedding = await _embeddingService.GetEmbeddingAsync(question);

            // 2. Query top-K relevant chunks from SQLite Vector Store
            var relevantChunks = await _vectorStore.SearchSimilarChunksAsync(questionEmbedding, topK);
            chatMessage.RetrievedChunks = relevantChunks;

            if (!relevantChunks.Any())
            {
                chatMessage.Answer = "No relevant document context found. Please upload documents first.";
                return chatMessage;
            }

            // 3. Construct RAG prompt
            var promptBuilder = new StringBuilder();
            promptBuilder.AppendLine("You are a helpful, accurate AI assistant for answering questions based ONLY on the provided document excerpts.");
            promptBuilder.AppendLine("Use the context below to answer the user's question. If the context does not contain enough information, state clearly that the uploaded documents do not contain the answer.");
            promptBuilder.AppendLine();
            promptBuilder.AppendLine("=== RETRIEVED DOCUMENT CONTEXTS ===");

            for (int i = 0; i < relevantChunks.Count; i++)
            {
                var chunk = relevantChunks[i];
                promptBuilder.AppendLine($"[Source {i + 1}: {chunk.DocumentName} (Chunk #{chunk.ChunkIndex}, Similarity: {chunk.SimilarityScore:P1})]");
                promptBuilder.AppendLine(chunk.Content);
                promptBuilder.AppendLine("---");
            }

            promptBuilder.AppendLine();
            promptBuilder.AppendLine($"USER QUESTION: {question}");
            promptBuilder.AppendLine("ANSWER:");

            // 4. Send request to Gemini Generation API
            var answer = await CallGeminiGenerationApiAsync(promptBuilder.ToString());
            chatMessage.Answer = answer;
        }
        catch (Exception ex)
        {
            chatMessage.ErrorMessage = ex.Message;
            chatMessage.Answer = "An error occurred while generating the answer. See details below.";
        }

        return chatMessage;
    }

    private async Task<string> CallGeminiGenerationApiAsync(string promptText)
    {
        var url = $"https://generativelanguage.googleapis.com/v1beta/models/{_modelName}:generateContent?key={_apiKey}";

        var requestPayload = new
        {
            contents = new[]
            {
                new
                {
                    parts = new[]
                    {
                        new { text = promptText }
                    }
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
                throw new HttpRequestException($"Gemini Generation API call failed (HTTP {response.StatusCode}): {errorText}");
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
            throw new HttpRequestException($"Gemini Generation API error after retries: {errBody}");
        }

        var jsonResponse = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(jsonResponse);

        if (doc.RootElement.TryGetProperty("candidates", out var candidatesProp) &&
            candidatesProp.GetArrayLength() > 0)
        {
            var firstCandidate = candidatesProp[0];
            if (firstCandidate.TryGetProperty("content", out var contentProp) &&
                contentProp.TryGetProperty("parts", out var partsProp) &&
                partsProp.GetArrayLength() > 0)
            {
                var textPart = partsProp[0];
                if (textPart.TryGetProperty("text", out var textVal))
                {
                    return textVal.GetString() ?? "No answer generated.";
                }
            }
        }

        throw new InvalidOperationException("Gemini Generation API returned unexpected JSON format.");
    }

    private void EnsureApiKeyConfigured()
    {
        if (string.IsNullOrWhiteSpace(_apiKey) || _apiKey.Contains("YOUR_GEMINI_API_KEY"))
        {
            throw new InvalidOperationException("Gemini API Key is missing or unconfigured. Please set 'Gemini:ApiKey' in appsettings.Development.json or the GEMINI_API_KEY environment variable.");
        }
    }
}
