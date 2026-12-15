namespace Ecoeex_Academy_Api.Services
{
    public class KnowledgeImageService
    {
        public const int MaxBytes = 2 * 1024 * 1024;

        private readonly IWebHostEnvironment _environment;

        public KnowledgeImageService(IWebHostEnvironment environment)
        {
            _environment = environment;
        }

        // The file type is decided by the file's first bytes, never by its name.
        private static string? DetectExtension(ReadOnlySpan<byte> bytes)
        {
            if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
                return ".jpg";
            if (bytes.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
                return ".png";
            if (bytes.Length >= 12 && bytes.StartsWith("RIFF"u8) && bytes.Slice(8, 4).SequenceEqual("WEBP"u8))
                return ".webp";
            return null;
        }

        public async Task<string> SaveAsync(IFormFile? file, CancellationToken cancellationToken)
        {
            if (file == null || file.Length == 0)
                throw new ArgumentException("Choose an image.");
            if (file.Length > MaxBytes)
                throw new ArgumentException("The image must be 2 MB or smaller.");

            using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer, cancellationToken);
            var bytes = buffer.ToArray();

            var extension = DetectExtension(bytes)
                ?? throw new ArgumentException("Only JPG, PNG and WebP images are allowed.");

            var webRoot = _environment.WebRootPath
                ?? Path.Combine(_environment.ContentRootPath, "wwwroot");
            var folder = Path.Combine(webRoot, "uploads", "knowledge");
            Directory.CreateDirectory(folder);

            var name = $"{Guid.NewGuid():N}{extension}";
            await File.WriteAllBytesAsync(Path.Combine(folder, name), bytes, cancellationToken);

            return KnowledgeContent.UploadPath + name;
        }
    }
}
