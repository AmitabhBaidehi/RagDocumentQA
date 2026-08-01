using Microsoft.AspNetCore.Mvc;
using RagDocumentQA.Core.Models;
using RagDocumentQA.Core.Services;

namespace RagDocumentQA.Web.Controllers;

public class DocumentsController : Controller
{
    private readonly IDocumentProcessor _documentProcessor;
    private readonly IEmbeddingService _embeddingService;
    private readonly IVectorStore _vectorStore;
    private readonly ILogger<DocumentsController> _logger;

    private const long MaxFileSizeBytes = 10 * 1024 * 1024; // 10MB limit

    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".txt", ".md"
    };

    private static readonly HashSet<string> AllowedMimeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "application/pdf",
        "text/plain",
        "text/markdown",
        "text/x-markdown",
        "application/octet-stream"
    };

    public DocumentsController(
        IDocumentProcessor documentProcessor,
        IEmbeddingService embeddingService,
        IVectorStore vectorStore,
        ILogger<DocumentsController> logger)
    {
        _documentProcessor = documentProcessor;
        _embeddingService = embeddingService;
        _vectorStore = vectorStore;
        _logger = logger;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var documents = await _vectorStore.GetDocumentsAsync();
        return View(documents);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Upload(IFormFile file)
    {
        if (file == null || file.Length == 0)
        {
            TempData["ErrorMessage"] = "Please select a file to upload.";
            return RedirectToAction(nameof(Index));
        }

        // 1. File Size Validation (Max 10MB)
        if (file.Length > MaxFileSizeBytes)
        {
            TempData["ErrorMessage"] = $"File size exceeds the 10MB limit (Uploaded: {(double)file.Length / (1024 * 1024):F2}MB). Please upload a smaller file.";
            return RedirectToAction(nameof(Index));
        }

        // 2. Extension Validation
        var extension = Path.GetExtension(file.FileName);
        if (string.IsNullOrEmpty(extension) || !AllowedExtensions.Contains(extension))
        {
            TempData["ErrorMessage"] = $"Unsupported file format '{extension}'. Only PDF (.pdf), Text (.txt), and Markdown (.md) files are supported.";
            return RedirectToAction(nameof(Index));
        }

        // 3. Content-Type (MIME) Validation
        if (!AllowedMimeTypes.Contains(file.ContentType))
        {
            TempData["ErrorMessage"] = $"Invalid MIME content type '{file.ContentType}'. Expected PDF, plain text, or Markdown.";
            return RedirectToAction(nameof(Index));
        }

        try
        {
            using var stream = file.OpenReadStream();
            var extractedText = await _documentProcessor.ExtractTextAsync(stream, file.FileName);

            if (string.IsNullOrWhiteSpace(extractedText))
            {
                TempData["ErrorMessage"] = $"Could not extract readable text from '{file.FileName}'. The file may be empty or unreadable.";
                return RedirectToAction(nameof(Index));
            }

            var textChunks = _documentProcessor.ChunkText(extractedText);

            if (!textChunks.Any())
            {
                TempData["ErrorMessage"] = "No text chunks generated from the document.";
                return RedirectToAction(nameof(Index));
            }

            var embeddings = await _embeddingService.GetEmbeddingsAsync(textChunks);

            var docMeta = new DocumentMeta
            {
                FileName = file.FileName,
                FileType = extension.ToLowerInvariant(),
                FileSize = file.Length,
                ChunkCount = textChunks.Count,
                UploadedAt = DateTime.UtcNow
            };

            var chunkModels = new List<DocumentChunk>();
            for (int i = 0; i < textChunks.Count; i++)
            {
                chunkModels.Add(new DocumentChunk
                {
                    DocumentId = docMeta.Id,
                    DocumentName = docMeta.FileName,
                    ChunkIndex = i,
                    Content = textChunks[i],
                    Embedding = embeddings[i]
                });
            }

            await _vectorStore.SaveDocumentWithChunksAsync(docMeta, chunkModels);

            TempData["SuccessMessage"] = $"Document '{file.FileName}' successfully processed and stored ({textChunks.Count} chunks indexed).";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing document upload for file: {FileName}", file.FileName);
            TempData["ErrorMessage"] = $"Failed to process document: {ex.Message}";
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            TempData["ErrorMessage"] = "Invalid document ID.";
            return RedirectToAction(nameof(Index));
        }

        try
        {
            var doc = await _vectorStore.GetDocumentByIdAsync(id);
            if (doc != null)
            {
                await _vectorStore.DeleteDocumentAsync(id);
                TempData["SuccessMessage"] = $"Document '{doc.FileName}' and all associated vector chunks deleted successfully.";
            }
            else
            {
                TempData["ErrorMessage"] = "Document not found.";
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error deleting document with ID: {DocumentId}", id);
            TempData["ErrorMessage"] = $"Error deleting document: {ex.Message}";
        }

        return RedirectToAction(nameof(Index));
    }
}
