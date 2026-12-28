using Ecoex_Academy_Api.DTO;
using Hangfire;

namespace Ecoex_Academy_Api.Services
{
    public interface ICertificateServices
    {
        Task SendCertificatesAsync(int courseId, CancellationToken cancellationToken);
        // Not run again by itself: nobody is to get the same certificate email twice.
        [AutomaticRetry(Attempts = 0)]
        Task SendCertificates_userAsync(int courseId, List<Get_Participants> obj_participants, CancellationToken cancellationToken);
    }
}
