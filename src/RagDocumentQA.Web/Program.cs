using RagDocumentQA.Core.Services;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddControllersWithViews();

// Register Core Services
builder.Services.AddSingleton<IDocumentProcessor, DocumentProcessor>();

var dbPath = builder.Configuration["VectorStore:DbPath"] ?? "rag_documents.db";
builder.Services.AddSingleton<IVectorStore>(sp => new SqliteVectorStore(dbPath));

builder.Services.AddHttpClient<IEmbeddingService, GeminiEmbeddingService>();
builder.Services.AddHttpClient<IChatService, GeminiChatService>();

var app = builder.Build();

// Initialize Vector Database tables and foreign keys schema on startup
using (var scope = app.Services.CreateScope())
{
    var vectorStore = scope.ServiceProvider.GetRequiredService<IVectorStore>();
    await vectorStore.InitializeAsync();
}

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();

app.UseRouting();

app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Documents}/{action=Index}/{id?}");

app.Run();
