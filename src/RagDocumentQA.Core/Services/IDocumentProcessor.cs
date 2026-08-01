namespace RagDocumentQA.Core.Services;

public interface IDocumentProcessor
{
    Task<string> ExtractTextAsync(Stream stream, string fileName);
    List<string> ChunkText(string text, int maxChunkSize = 2000, int overlapSize = 200);
}
