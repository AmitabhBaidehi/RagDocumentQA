using RagDocumentQA.Core.Models;

namespace RagDocumentQA.Core.Services;

public interface IChatService
{
    Task<ChatMessage> AskQuestionAsync(string question, int topK = 3);
}
