using Ecoex_Academy_Api.Model;
using System.Text.RegularExpressions;

namespace Ecoex_Academy_Api.Services.Mailing
{
    /// <summary>Pictures used in mails, kept in wwwroot/uploads/email so mail apps can fetch them.</summary>
    public sealed partial class EmailImages
    {
        public const int MaxBytes = 2 * 1024 * 1024;

        private readonly IWebHostEnvironment _environment;

        public EmailImages(IWebHostEnvironment environment) => _environment = environment;

        [GeneratedRegex(@"^/uploads/email/[0-9a-f]{32}\.(jpg|png|gif)$")]
        private static partial Regex OurPath();

        public static bool IsPath(string? path) => path != null && (path == EmailFooter.Default().ImagePath || OurPath().IsMatch(path));

        private string Root => _environment.WebRootPath ?? Path.Combine(_environment.ContentRootPath, "wwwroot");

        public bool Exists(string? path) => IsPath(path) && File.Exists(Path.Combine(Root, path!.TrimStart('/')));

        /// <summary>Saves a JPG, PNG or GIF of up to 2 MB and returns its path.</summary>
        public async Task<(string? Path, string? Error)> SaveAsync(IFormFile? file)
        {
            if (file == null || file.Length == 0) return (null, "Choose an image.");
            if (file.Length > MaxBytes) return (null, "The image must be 2 MB or smaller.");

            using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer);
            var bytes = buffer.ToArray();

            // The type is decided by the file's first bytes, never by its name.
            var extension = DetectExtension(bytes);
            if (extension == null) return (null, "Only JPG, PNG and GIF images are allowed.");

            var folder = System.IO.Path.Combine(Root, "uploads", "email");
            Directory.CreateDirectory(folder);
            var name = $"{Guid.NewGuid():N}{extension}";
            await File.WriteAllBytesAsync(System.IO.Path.Combine(folder, name), bytes);
            return ($"/uploads/email/{name}", null);
        }

        private static string? DetectExtension(ReadOnlySpan<byte> bytes)
        {
            if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF) return ".jpg";
            if (bytes.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return ".png";
            if (bytes.StartsWith("GIF87a"u8) || bytes.StartsWith("GIF89a"u8)) return ".gif";
            return null;
        }
    }
}
