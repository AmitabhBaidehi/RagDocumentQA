# RagDocumentQA

[![CI](https://github.com/AmitabhBaidehi/RagDocumentQA/actions/workflows/ci.yml/badge.svg)](https://github.com/AmitabhBaidehi/RagDocumentQA/actions/workflows/ci.yml)

A standalone .NET 8 ASP.NET Core MVC web application for Document Q&A powered by **Retrieval-Augmented Generation (RAG)**, local **SQLite Vector Storage**, and the **Google Gemini API**.

---

## 🌟 Overview

**RagDocumentQA** lets users upload documents (**PDF, TXT, MD**), automatically extracts and chunks text passages, embeds them into a local SQLite vector store, and performs vector semantic search to answer natural language questions with source citations using Google Gemini (`gemini-embedding-001` and `gemini-2.0-flash`).

---

## 🏗️ Architecture & Project Structure

```text
RagDocumentQA/
├── RagDocumentQA.sln
├── src/
│   ├── RagDocumentQA.Core/
│   │   ├── Models/
│   │   │   ├── DocumentChunk.cs      # Vector chunk model & similarity score
│   │   │   ├── DocumentMeta.cs       # Document metadata
│   │   │   └── ChatMessage.cs        # Q&A conversation & citation model
│   │   └── Services/
│   │       ├── IDocumentProcessor.cs # Text extraction (PDF/TXT/MD) & chunking
│   │       ├── DocumentProcessor.cs
│   │       ├── IVectorStore.cs       # SQLite vector database contract
│   │       ├── SqliteVectorStore.cs   # SQLite vector store & Cosine Similarity
│   │       ├── IEmbeddingService.cs  # Google Gemini embedding API
│   │       ├── GeminiEmbeddingService.cs
│   │       ├── IChatService.cs       # RAG pipeline & gemini-2.0-flash API
│   │       └── GeminiChatService.cs
│   └── RagDocumentQA.Web/
│       ├── Controllers/
│       │   ├── DocumentsController.cs # Upload, list, and cascade delete
│       │   └── ChatController.cs      # RAG Q&A interface
│       ├── Views/
│       │   ├── Documents/             # Upload UI & document management
│       │   └── Chat/                  # Interactive Q&A chat & source citations
│       ├── appsettings.json
│       ├── appsettings.Development.json.example
│       └── Program.cs
├── .github/workflows/ci.yml           # CI build verification
├── .gitignore
└── README.md
```

---

## 💡 Technical Implementation & RAG Flow

1. **Document Ingestion & Chunking**:
   - Accepts `.pdf`, `.txt`, and `.md` files up to **10MB**.
   - Uses `UglyToad.PdfPig` for pure C# PDF text extraction.
   - Chunks text into passages of ~500 tokens (~2000 characters) with ~50 tokens (~200 characters) overlap.

2. **Vector Embeddings & Storage**:
   - Calls Google Gemini `gemini-embedding-001` via REST `HttpClient`.
   - Embeddings are stored as binary `BLOB` fields in a local SQLite database (`rag_documents.db`).
   - Retries with exponential backoff on HTTP 429 rate limit or 5xx server errors.

3. **Retrieval-Augmented Generation (RAG)**:
   - When a user asks a question, the query is embedded using `gemini-embedding-001`.
   - Performs top-K Cosine Similarity search over stored float arrays in C#.
   - Assembles a structured prompt containing the top retrieved context chunks.
   - Calls Google Gemini `gemini-2.0-flash` to generate a precise answer with explicit source citations.

---

## ⚙️ Vector Store Rationale

We chose **SQLite with in-memory C# Cosine Similarity** over native C vector extensions (like `sqlite-vec`):
- **Cross-Platform Stability**: Pure C# execution guarantees 100% platform portability across Windows, Linux, and macOS without compiling or bundling native C/C++ binaries.
- **Cascading Deletes**: SQLite connections explicitly execute `PRAGMA foreign_keys = ON;` on initialization. Deleting a document automatically cascades and removes all associated document chunks from the database, preventing orphaned vector rows.

---

## 🔄 How to Switch AI Providers (OpenAI, Ollama, Azure OpenAI, etc.)

Because **RagDocumentQA** follows clean architecture principles (Dependency Injection & Interface Segregation), swapping Google Gemini for OpenAI, Azure OpenAI, or a local Ollama server requires **zero changes** to controllers, views, UI layouts, document chunking, or SQLite vector storage.

### 📋 Summary Matrix: What Changes & What Stays the Same

| Component | File / Location | Action Required |
|---|---|---|
| **API Keys & Model Config** | `appsettings.Development.json` | Add provider API key & model names |
| **Embedding Service** | `src/RagDocumentQA.Core/Services/` | Implement `IEmbeddingService` |
| **Chat/Generation Service** | `src/RagDocumentQA.Core/Services/` | Implement `IChatService` |
| **Dependency Injection** | `src/RagDocumentQA.Web/Program.cs` | Swap DI registrations in 2 lines |
| **UI & Controllers** | `Controllers/`, `Views/` | **Zero Changes** (Pure Interface Consumption) |
| **Vector DB & Chunking** | `SqliteVectorStore.cs`, `DocumentProcessor.cs` | **Zero Changes** (Dynamic Array Serialization) |

### Step-by-Step Guide

#### 1. Implement `IEmbeddingService`
Create a new service in `src/RagDocumentQA.Core/Services/` (e.g., `OpenAiEmbeddingService.cs`):
```csharp
public class OpenAiEmbeddingService : IEmbeddingService
{
    private readonly HttpClient _httpClient;
    private readonly string _apiKey;

    public OpenAiEmbeddingService(HttpClient httpClient, IConfiguration config)
    {
        _httpClient = httpClient;
        _apiKey = config["OpenAI:ApiKey"]!;
    }

    public async Task<float[]> GetEmbeddingAsync(string text)
    {
        // Send POST request to https://api.openai.com/v1/embeddings (model: text-embedding-3-small)
        // Parse & return float[] vector
    }

    public async Task<List<float[]>> GetEmbeddingsAsync(List<string> texts)
    {
        // Batch embed list of text strings
    }
}
```

#### 2. Implement `IChatService`
Create a new service in `src/RagDocumentQA.Core/Services/` (e.g., `OpenAiChatService.cs`):
```csharp
public class OpenAiChatService : IChatService
{
    private readonly HttpClient _httpClient;
    private readonly IEmbeddingService _embeddingService;
    private readonly IVectorStore _vectorStore;

    public OpenAiChatService(HttpClient httpClient, IEmbeddingService embeddingService, IVectorStore vectorStore, IConfiguration config)
    {
        _httpClient = httpClient;
        _embeddingService = embeddingService;
        _vectorStore = vectorStore;
    }

    public async Task<ChatMessage> AskQuestionAsync(string question, int topK = 3)
    {
        // 1. Embed question using _embeddingService
        // 2. Retrieve top-K chunks via _vectorStore.SearchSimilarChunksAsync
        // 3. Construct prompt with retrieved context
        // 4. Call OpenAI Chat Completions API (https://api.openai.com/v1/chat/completions - gpt-4o-mini)
        // 5. Return ChatMessage containing answer & retrieved chunks
    }
}
```

#### 3. Update Dependency Injection (`Program.cs`)
Modify service registrations in `src/RagDocumentQA.Web/Program.cs`:
```csharp
// Replace Gemini services with your new provider implementations
builder.Services.AddHttpClient<IEmbeddingService, OpenAiEmbeddingService>();
builder.Services.AddHttpClient<IChatService, OpenAiChatService>();
```

#### 4. Update Configuration (`appsettings.Development.json`)
```json
{
  "OpenAI": {
    "ApiKey": "sk-your-openai-api-key",
    "EmbeddingModel": "text-embedding-3-small",
    "ChatModel": "gpt-4o-mini"
  }
}
```

> 💡 **Dynamic Vector Compatibility**: `SqliteVectorStore` dynamically serializes `float[]` vectors of any length (e.g. 1536 for OpenAI `text-embedding-3-small` or 768 for Ollama `nomic-embed-text`). You do **not** need to alter database tables or schemas when changing embedding vector dimensions.


---

## 🚀 Getting Started

### Prerequisites
- [.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- A Google Gemini API Key (obtain from [Google AI Studio](https://aistudio.google.com/))

### Setup Instructions

1. **Clone Repository**:
   ```bash
   git clone https://github.com/AmitabhBaidehi/RagDocumentQA.git
   cd RagDocumentQA
   ```

2. **Configure API Key**:
   Copy the example configuration file to `appsettings.Development.json`:
   ```bash
   cp src/RagDocumentQA.Web/appsettings.Development.json.example src/RagDocumentQA.Web/appsettings.Development.json
   ```
   Edit `appsettings.Development.json` and insert your Gemini API Key:
   ```json
   {
     "Gemini": {
       "ApiKey": "YOUR_ACTUAL_GEMINI_API_KEY_HERE"
     }
   }
   ```
   *(Alternatively, set the `GEMINI_API_KEY` environment variable).*

3. **Build & Run**:
   ```bash
   dotnet build RagDocumentQA.sln
   dotnet run --project src/RagDocumentQA.Web
   ```
   Open your browser at `https://localhost:7000` or `http://localhost:5000`.

---

## 🛡️ Security & Secret Protection

- `appsettings.Development.json` is explicitly listed in `.gitignore` to guarantee secrets are never committed to version control.
- `appsettings.Development.json.example` is committed as a template for developers.

---

## 📌 Known Limitations (Scope & Design Decisions)

- **Single-User Tool**: Designed for local development and standalone execution without multi-user auth/login.
- **Synchronous Response**: Responses are returned synchronously (no streaming WebSocket/SSE responses in this pass).
- **File Format Support**: Supports PDF, TXT, and Markdown files up to 10MB.
- **Gemini Model Selection**: Configured to use `gemini-embedding-001` (3072 dimensions) for embeddings and `gemini-2.0-flash` for generation via `appsettings.json` (with code fallback defaults `text-embedding-004` and `gemini-1.5-flash`). Querying `ModelService.ListModels` on the Gemini REST API confirmed `gemini-embedding-001` and `gemini-2.0-flash` are actively supported and accessible on the standard API tier. `SqliteVectorStore` dynamically serializes float array lengths without any hardcoded dimension assumptions.
- **PDF Dependency Note**: Uses `UglyToad.PdfPig` (`1.7.0-custom-5`) for pure C# PDF text extraction. Upstream `UglyToad.PdfPig` currently publishes all packages on NuGet.org under prerelease tags, requiring a prerelease package reference.
- **Manual Verification**: Automated unit test project is omitted in this pass; verification is performed via `dotnet build` and manual end-to-end testing.

---

## Suggested GitHub Topics

`dotnet`, `csharp`, `aspnet-core`, `rag`, `gemini`, `sqlite`, `vector-search`, `embeddings`, `pdfpig`, `ai-engineering`, `mvc`

## Roadmap

- Add automated xUnit/NUnit unit & integration tests
- Streaming response support (SSE)
- Optional local embedding/chat provider implementation (Ollama)

## 📄 License
MIT License
