using Google.Apis.Auth;

namespace Ecoex_Academy_Api.Services.Academy
{
    public record GooglePerson(string? Email, string? Name);

    public interface IGoogleIdentity
    {
        Task<GooglePerson?> VerifyAsync(string? idToken);
    }

    /// <summary>Checks Google's signature and that the token was issued for our Google app.</summary>
    public class GoogleIdentity : IGoogleIdentity
    {
        private readonly IConfiguration _config;

        public GoogleIdentity(IConfiguration config)
        {
            _config = config;
        }

        public async Task<GooglePerson?> VerifyAsync(string? idToken)
        {
            var clientId = _config["Authentication:Google:ClientId"];
            if (string.IsNullOrWhiteSpace(idToken) || string.IsNullOrWhiteSpace(clientId))
                return null;

            try
            {
                var payload = await GoogleJsonWebSignature.ValidateAsync(idToken,
                    new GoogleJsonWebSignature.ValidationSettings { Audience = new[] { clientId } });

                return new GooglePerson(payload.EmailVerified ? payload.Email : null, payload.Name);
            }
            catch (InvalidJwtException)
            {
                return null;
            }
        }
    }
}
