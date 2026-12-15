using System.Text.RegularExpressions;

namespace Ecoeex_Academy_Api.Services
{
    // Stores the ready-made HTML pages of Knowledge cards in wwwroot/knowledge.
    public partial class KnowledgeHtmlService
    {
        public const int MaxBytes = 5 * 1024 * 1024;
        private const string UrlPath = "/knowledge/";

        private readonly IWebHostEnvironment _environment;

        public KnowledgeHtmlService(IWebHostEnvironment environment)
        {
            _environment = environment;
        }

        [GeneratedRegex(@"^/knowledge/[a-z0-9-]+\.html$")]
        private static partial Regex UploadedFile();

        // Only files uploaded through this API may be stored on a card.
        public static bool IsUploadedFile(string? url) =>
            string.IsNullOrEmpty(url) || UploadedFile().IsMatch(url);

        // Text that starts with a tag. Binary files contain zero bytes.
        private static bool LooksLikeHtml(ReadOnlySpan<byte> bytes)
        {
            if (bytes.Contains((byte)0)) return false;
            if (bytes.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) bytes = bytes[3..];
            foreach (var b in bytes)
                if (!char.IsWhiteSpace((char)b))
                    return b == '<';
            return false;
        }

        // Returns the address of the saved file: /knowledge/name-yyyyMMddHHmmss.html
        public async Task<string> SaveAsync(IFormFile? file, CancellationToken cancellationToken)
        {
            if (file == null || file.Length == 0)
                throw new ArgumentException("Choose an HTML file.");
            if (file.Length > MaxBytes)
                throw new ArgumentException("The HTML file must be 5 MB or smaller.");
            if (Path.GetExtension(file.FileName).ToLowerInvariant() is not (".html" or ".htm"))
                throw new ArgumentException("Only .html files are allowed.");

            using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer, cancellationToken);
            var bytes = buffer.ToArray();
            if (!LooksLikeHtml(bytes))
                throw new ArgumentException("This does not look like an HTML file.");

            var webRoot = _environment.WebRootPath
                ?? Path.Combine(_environment.ContentRootPath, "wwwroot");
            var folder = Path.Combine(webRoot, "knowledge");
            Directory.CreateDirectory(folder);

            // The uploaded name is reduced to letters, numbers and hyphens.
            var name = KnowledgeContent.Slugify(Path.GetFileNameWithoutExtension(file.FileName));
            if (name.Length > 60) name = name[..60].Trim('-');
            if (name.Length == 0) name = "page";
            var stamp = DateTime.Now.ToString("yyyyMMddHHmmss");

            var fileName = $"{name}-{stamp}.html";
            for (var copy = 2; File.Exists(Path.Combine(folder, fileName)); copy++)
                fileName = $"{name}-{stamp}-{copy}.html";

            await File.WriteAllBytesAsync(Path.Combine(folder, fileName), bytes, cancellationToken);
            return UrlPath + fileName;
        }
    }
}
