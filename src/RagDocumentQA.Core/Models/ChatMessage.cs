namespace RagDocumentQA.Core.Models;

public class ChatMessage
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Question { get; set; } = string.Empty;
    public string Answer { get; set; } = string.Empty;
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    public List<DocumentChunk> RetrievedChunks { get; set; } = new();
    public string? ErrorMessage { get; set; }
}
