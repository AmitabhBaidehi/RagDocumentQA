using Microsoft.AspNetCore.Mvc;
using RagDocumentQA.Core.Models;
using RagDocumentQA.Core.Services;

namespace RagDocumentQA.Web.Controllers;

public class ChatController : Controller
{
    private readonly IChatService _chatService;
    private readonly IVectorStore _vectorStore;
    private readonly ILogger<ChatController> _logger;

    public ChatController(
        IChatService chatService,
        IVectorStore vectorStore,
        ILogger<ChatController> logger)
    {
        _chatService = chatService;
        _vectorStore = vectorStore;
        _logger = logger;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var docs = await _vectorStore.GetDocumentsAsync();
        ViewBag.DocumentCount = docs.Count;
        return View(new ChatMessage());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Ask(string question)
    {
        var docs = await _vectorStore.GetDocumentsAsync();
        ViewBag.DocumentCount = docs.Count;

        if (string.IsNullOrWhiteSpace(question))
        {
            var msg = new ChatMessage
            {
                ErrorMessage = "Please type a question before submitting."
            };
            return View("Index", msg);
        }

        try
        {
            var chatResult = await _chatService.AskQuestionAsync(question);
            return View("Index", chatResult);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing user chat question");
            var errorMsg = new ChatMessage
            {
                Question = question,
                ErrorMessage = $"Failed to get answer: {ex.Message}"
            };
            return View("Index", errorMsg);
        }
    }
}
