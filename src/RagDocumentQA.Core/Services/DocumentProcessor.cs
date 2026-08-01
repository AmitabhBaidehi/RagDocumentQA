using System.Text;
using UglyToad.PdfPig;

namespace RagDocumentQA.Core.Services;

public class DocumentProcessor : IDocumentProcessor
{
    public async Task<string> ExtractTextAsync(Stream stream, string fileName)
    {
        ArgumentNullException.ThrowIfNull(stream);

        var extension = Path.GetExtension(fileName).ToLowerInvariant();

        return extension switch
        {
            ".pdf" => ExtractPdfText(stream),
            ".txt" or ".md" => await ExtractPlainTextAsync(stream),
            _ => throw new NotSupportedException($"Unsupported file type: '{extension}'. Supported types are .pdf, .txt, .md.")
        };
    }

    private static string ExtractPdfText(Stream stream)
    {
        var sb = new StringBuilder();
        using var pdf = PdfDocument.Open(stream);
        foreach (var page in pdf.GetPages())
        {
            var text = page.Text;
            if (!string.IsNullOrWhiteSpace(text))
            {
                sb.AppendLine(text);
            }
        }
        return sb.ToString();
    }

    private static async Task<string> ExtractPlainTextAsync(Stream stream)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
        return await reader.ReadToEndAsync();
    }

    /// <summary>
    /// Chunks text into segments of approximately maxChunkSize characters (~500 tokens),
    /// with an overlap of overlapSize characters (~50 tokens).
    /// Prefers splitting on paragraph/line boundaries.
    /// </summary>
    public List<string> ChunkText(string text, int maxChunkSize = 2000, int overlapSize = 200)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new List<string>();
        }

        var chunks = new List<string>();
        var paragraphs = text.Split(new[] { "\r\n\r\n", "\n\n", "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);

        var currentChunk = new StringBuilder();

        foreach (var para in paragraphs)
        {
            var trimmedPara = para.Trim();
            if (string.IsNullOrWhiteSpace(trimmedPara)) continue;

            if (currentChunk.Length + trimmedPara.Length + 1 <= maxChunkSize)
            {
                if (currentChunk.Length > 0)
                {
                    currentChunk.Append("\n");
                }
                currentChunk.Append(trimmedPara);
            }
            else
            {
                if (currentChunk.Length > 0)
                {
                    chunks.Add(currentChunk.ToString());
                }

                // Create overlapping prefix from current chunk if possible
                var previousText = currentChunk.ToString();
                currentChunk.Clear();

                if (previousText.Length > overlapSize)
                {
                    var overlapText = previousText.Substring(previousText.Length - overlapSize);
                    currentChunk.Append(overlapText).Append("\n");
                }

                // If paragraph itself is longer than maxChunkSize, split by length
                if (trimmedPara.Length > maxChunkSize)
                {
                    var subChunks = SplitLargeText(trimmedPara, maxChunkSize, overlapSize);
                    foreach (var sub in subChunks)
                    {
                        if (currentChunk.Length > 0)
                        {
                            chunks.Add(currentChunk.ToString());
                            currentChunk.Clear();
                        }
                        chunks.Add(sub);
                    }
                }
                else
                {
                    currentChunk.Append(trimmedPara);
                }
            }
        }

        if (currentChunk.Length > 0)
        {
            chunks.Add(currentChunk.ToString());
        }

        return chunks;
    }

    private static List<string> SplitLargeText(string text, int chunkSize, int overlapSize)
    {
        var result = new List<string>();
        var index = 0;

        while (index < text.Length)
        {
            var length = Math.Min(chunkSize, text.Length - index);
            result.Add(text.Substring(index, length));
            index += (chunkSize - overlapSize);
            if (index >= text.Length - overlapSize && index < text.Length)
            {
                break;
            }
        }

        return result;
    }
}
