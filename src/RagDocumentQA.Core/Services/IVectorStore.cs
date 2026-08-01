using RagDocumentQA.Core.Models;

namespace RagDocumentQA.Core.Services;

public interface IVectorStore
{
    Task InitializeAsync();
    Task SaveDocumentWithChunksAsync(DocumentMeta document, List<DocumentChunk> chunks);
    Task<List<DocumentMeta>> GetDocumentsAsync();
    Task<DocumentMeta?> GetDocumentByIdAsync(string id);
    Task<bool> DeleteDocumentAsync(string id);
    Task<List<DocumentChunk>> SearchSimilarChunksAsync(float[] queryEmbedding, int topK = 3);
    Task<int> GetChunkCountForDocumentAsync(string documentId);
}
