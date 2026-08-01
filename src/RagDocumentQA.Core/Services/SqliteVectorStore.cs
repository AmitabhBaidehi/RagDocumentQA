using Microsoft.Data.Sqlite;
using RagDocumentQA.Core.Models;

namespace RagDocumentQA.Core.Services;

public class SqliteVectorStore : IVectorStore
{
    private readonly string _connectionString;

    public SqliteVectorStore(string dbPath = "rag_documents.db")
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true
        };
        _connectionString = builder.ConnectionString;
    }

    private async Task<SqliteConnection> GetOpenConnectionAsync()
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();

        // Enforce Foreign Keys explicitly on every connection
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA foreign_keys = ON;";
        await command.ExecuteNonQueryAsync();

        return connection;
    }

    public async Task InitializeAsync()
    {
        using var connection = await GetOpenConnectionAsync();
        using var transaction = await connection.BeginTransactionAsync();

        var createDocumentsTable = @"
            CREATE TABLE IF NOT EXISTS Documents (
                Id TEXT PRIMARY KEY,
                FileName TEXT NOT NULL,
                FileType TEXT NOT NULL,
                FileSize INTEGER NOT NULL,
                ChunkCount INTEGER NOT NULL,
                UploadedAt TEXT NOT NULL
            );";

        var createChunksTable = @"
            CREATE TABLE IF NOT EXISTS DocumentChunks (
                Id TEXT PRIMARY KEY,
                DocumentId TEXT NOT NULL,
                DocumentName TEXT NOT NULL,
                ChunkIndex INTEGER NOT NULL,
                Content TEXT NOT NULL,
                Embedding BLOB NOT NULL,
                FOREIGN KEY (DocumentId) REFERENCES Documents(Id) ON DELETE CASCADE
            );";

        using (var cmd = connection.CreateCommand())
        {
            cmd.Transaction = (SqliteTransaction)transaction;
            cmd.CommandText = createDocumentsTable;
            await cmd.ExecuteNonQueryAsync();

            cmd.CommandText = createChunksTable;
            await cmd.ExecuteNonQueryAsync();
        }

        await transaction.CommitAsync();
    }

    public async Task SaveDocumentWithChunksAsync(DocumentMeta document, List<DocumentChunk> chunks)
    {
        using var connection = await GetOpenConnectionAsync();
        using var transaction = await connection.BeginTransactionAsync();

        var insertDocSql = @"
            INSERT INTO Documents (Id, FileName, FileType, FileSize, ChunkCount, UploadedAt)
            VALUES (@Id, @FileName, @FileType, @FileSize, @ChunkCount, @UploadedAt);";

        using (var cmd = connection.CreateCommand())
        {
            cmd.Transaction = (SqliteTransaction)transaction;
            cmd.CommandText = insertDocSql;
            cmd.Parameters.AddWithValue("@Id", document.Id);
            cmd.Parameters.AddWithValue("@FileName", document.FileName);
            cmd.Parameters.AddWithValue("@FileType", document.FileType);
            cmd.Parameters.AddWithValue("@FileSize", document.FileSize);
            cmd.Parameters.AddWithValue("@ChunkCount", document.ChunkCount);
            cmd.Parameters.AddWithValue("@UploadedAt", document.UploadedAt.ToString("o"));
            await cmd.ExecuteNonQueryAsync();
        }

        var insertChunkSql = @"
            INSERT INTO DocumentChunks (Id, DocumentId, DocumentName, ChunkIndex, Content, Embedding)
            VALUES (@Id, @DocumentId, @DocumentName, @ChunkIndex, @Content, @Embedding);";

        foreach (var chunk in chunks)
        {
            using var cmd = connection.CreateCommand();
            cmd.Transaction = (SqliteTransaction)transaction;
            cmd.CommandText = insertChunkSql;
            cmd.Parameters.AddWithValue("@Id", chunk.Id);
            cmd.Parameters.AddWithValue("@DocumentId", document.Id);
            cmd.Parameters.AddWithValue("@DocumentName", document.FileName);
            cmd.Parameters.AddWithValue("@ChunkIndex", chunk.ChunkIndex);
            cmd.Parameters.AddWithValue("@Content", chunk.Content);
            cmd.Parameters.AddWithValue("@Embedding", FloatArrayToByteArray(chunk.Embedding));
            await cmd.ExecuteNonQueryAsync();
        }

        await transaction.CommitAsync();
    }

    public async Task<List<DocumentMeta>> GetDocumentsAsync()
    {
        var result = new List<DocumentMeta>();
        using var connection = await GetOpenConnectionAsync();

        var sql = "SELECT Id, FileName, FileType, FileSize, ChunkCount, UploadedAt FROM Documents ORDER BY UploadedAt DESC;";
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;

        using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            result.Add(new DocumentMeta
            {
                Id = reader.GetString(0),
                FileName = reader.GetString(1),
                FileType = reader.GetString(2),
                FileSize = reader.GetInt64(3),
                ChunkCount = reader.GetInt32(4),
                UploadedAt = DateTime.Parse(reader.GetString(5))
            });
        }

        return result;
    }

    public async Task<DocumentMeta?> GetDocumentByIdAsync(string id)
    {
        using var connection = await GetOpenConnectionAsync();

        var sql = "SELECT Id, FileName, FileType, FileSize, ChunkCount, UploadedAt FROM Documents WHERE Id = @Id;";
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("@Id", id);

        using var reader = await cmd.ExecuteReaderAsync();
        if (await reader.ReadAsync())
        {
            return new DocumentMeta
            {
                Id = reader.GetString(0),
                FileName = reader.GetString(1),
                FileType = reader.GetString(2),
                FileSize = reader.GetInt64(3),
                ChunkCount = reader.GetInt32(4),
                UploadedAt = DateTime.Parse(reader.GetString(5))
            };
        }

        return null;
    }

    public async Task<bool> DeleteDocumentAsync(string id)
    {
        using var connection = await GetOpenConnectionAsync();

        var sql = "DELETE FROM Documents WHERE Id = @Id;";
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("@Id", id);

        int rowsAffected = await cmd.ExecuteNonQueryAsync();

        // Verification check: ensure no orphan chunks remain for this document ID
        int remainingChunks = await GetChunkCountForDocumentAsync(id);
        if (remainingChunks > 0)
        {
            throw new InvalidOperationException($"Cascade delete verification failed! Document {id} was deleted, but {remainingChunks} orphaned chunks remain.");
        }

        return rowsAffected > 0;
    }

    public async Task<int> GetChunkCountForDocumentAsync(string documentId)
    {
        using var connection = await GetOpenConnectionAsync();

        var sql = "SELECT COUNT(*) FROM DocumentChunks WHERE DocumentId = @DocumentId;";
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("@DocumentId", documentId);

        var countObj = await cmd.ExecuteScalarAsync();
        return Convert.ToInt32(countObj);
    }

    public async Task<List<DocumentChunk>> SearchSimilarChunksAsync(float[] queryEmbedding, int topK = 3)
    {
        if (queryEmbedding == null || queryEmbedding.Length == 0)
        {
            return new List<DocumentChunk>();
        }

        var allChunks = new List<DocumentChunk>();
        using var connection = await GetOpenConnectionAsync();

        var sql = "SELECT Id, DocumentId, DocumentName, ChunkIndex, Content, Embedding FROM DocumentChunks;";
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;

        using (var reader = await cmd.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                var rawBytes = (byte[])reader["Embedding"];
                var embedding = ByteArrayToFloatArray(rawBytes);

                var chunk = new DocumentChunk
                {
                    Id = reader.GetString(0),
                    DocumentId = reader.GetString(1),
                    DocumentName = reader.GetString(2),
                    ChunkIndex = reader.GetInt32(3),
                    Content = reader.GetString(4),
                    Embedding = embedding
                };

                chunk.SimilarityScore = CalculateCosineSimilarity(queryEmbedding, embedding);
                allChunks.Add(chunk);
            }
        }

        return allChunks
            .OrderByDescending(c => c.SimilarityScore)
            .Take(topK)
            .ToList();
    }

    private static double CalculateCosineSimilarity(float[] vectorA, float[] vectorB)
    {
        if (vectorA.Length != vectorB.Length || vectorA.Length == 0) return 0.0;

        double dotProduct = 0.0;
        double normA = 0.0;
        double normB = 0.0;

        for (int i = 0; i < vectorA.Length; i++)
        {
            dotProduct += vectorA[i] * vectorB[i];
            normA += vectorA[i] * vectorA[i];
            normB += vectorB[i] * vectorB[i];
        }

        if (normA == 0.0 || normB == 0.0) return 0.0;

        return dotProduct / (Math.Sqrt(normA) * Math.Sqrt(normB));
    }

    private static byte[] FloatArrayToByteArray(float[] floatArray)
    {
        var byteArray = new byte[floatArray.Length * sizeof(float)];
        Buffer.BlockCopy(floatArray, 0, byteArray, 0, byteArray.Length);
        return byteArray;
    }

    private static float[] ByteArrayToFloatArray(byte[] byteArray)
    {
        var floatArray = new float[byteArray.Length / sizeof(float)];
        Buffer.BlockCopy(byteArray, 0, floatArray, 0, byteArray.Length);
        return floatArray;
    }
}
