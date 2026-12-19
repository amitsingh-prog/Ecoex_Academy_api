using Microsoft.AspNetCore.Http;

namespace Ecoeex_Academy_Api.Services
{
    public class FileUploadService : IFileUploadService
    {
        private readonly IWebHostEnvironment _environment;

        private readonly string[] _allowedExtensions =
        {
            ".jpg",
            ".jpeg",
            ".png"
        };

        private const long MaxFileSize =
            5 * 1024 * 1024; // 5 MB


        public FileUploadService(IWebHostEnvironment environment)
        {
            _environment = environment;
        }


        public async Task<string> SavePaymentImageAsync(IFormFile file)
        {
            if (file == null || file.Length == 0)
            {
                throw new ArgumentException(
                    "Payment image is required.");
            }


            // ==========================================
            // CHECK FILE SIZE
            // ==========================================

            if (file.Length > MaxFileSize)
            {
                throw new ArgumentException(
                    "Payment image must be less than 5 MB.");
            }


            // ==========================================
            // CHECK EXTENSION
            // ==========================================

            var extension =
                Path.GetExtension(file.FileName)
                    .ToLowerInvariant();

            if (!_allowedExtensions.Contains(extension))
            {
                throw new ArgumentException(
                    "Only JPG, JPEG and PNG images are allowed.");
            }


            // ==========================================
            // CREATE UPLOAD DIRECTORY
            // ==========================================

            var uploadFolder =
                Path.Combine(
                    _environment.ContentRootPath,
                    "App_Data",
                    "payments"
                );

            if (!Directory.Exists(uploadFolder))
            {
                Directory.CreateDirectory(uploadFolder);
            }


            // ==========================================
            // UNIQUE FILE NAME
            // ==========================================

            var fileName =
                $"{Guid.NewGuid():N}{extension}";


            var filePath =
                Path.Combine(
                    uploadFolder,
                    fileName
                );


            // ==========================================
            // SAVE FILE
            // ==========================================

            await using var stream =
                new FileStream(
                    filePath,
                    FileMode.Create
                );

            await file.CopyToAsync(stream);


            // ==========================================
            // RETURN WEB PATH
            // ==========================================

            return $"/private/payments/{fileName}";
        }
    }
}