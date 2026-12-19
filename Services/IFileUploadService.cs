namespace Ecoeex_Academy_Api.Services
{
    public interface IFileUploadService
    {

        Task<string> SavePaymentImageAsync(IFormFile file);


    }
}
