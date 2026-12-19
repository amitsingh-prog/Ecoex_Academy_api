using Ecoeex_Academy_Api.Model;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

namespace Ecoex_Academy_Api.Services.Academy
{
    /// <summary>Only the Academy site's server, which knows the shared key, may call these endpoints.</summary>
    public sealed class AcademyClientAttribute : Attribute, IAuthorizationFilter
    {
        public void OnAuthorization(AuthorizationFilterContext context)
        {
            var expected = context.HttpContext.RequestServices.GetRequiredService<IConfiguration>()["Academy:ClientKey"];
            var given = context.HttpContext.Request.Headers["X-Academy-Key"].ToString();

            if (string.IsNullOrWhiteSpace(expected))
            {
                context.Result = new ObjectResult(new { success = false, message = "Academy access is not configured." }) { StatusCode = 503 };
            }
            else if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(given)))
            {
                context.Result = new ObjectResult(new { success = false, message = "Not allowed." }) { StatusCode = 403 };
            }
        }
    }

    /// <summary>Tokens for Academy users. Their audience differs, so admin endpoints reject them.</summary>
    public class StudentTokens
    {
        public const string Scheme = "Student";
        public const string Role = "Student";
        public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

        private readonly IConfiguration _config;

        public StudentTokens(IConfiguration config)
        {
            _config = config;
        }

        public static string Audience(IConfiguration config) =>
            config["Jwt:StudentAudience"] ?? "ecoex-academy-student";

        public object For(User user)
        {
            var claims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, user.UserId.ToString()),
                new Claim(ClaimTypes.Email, user.Email ?? ""),
                new Claim(ClaimTypes.Role, Role)
            };

            var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_config["Jwt:Key"]!));
            var token = new JwtSecurityToken(
                _config["Jwt:Issuer"],
                Audience(_config),
                claims,
                expires: DateTime.UtcNow.Add(Lifetime),
                signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));

            return new
            {
                token = new JwtSecurityTokenHandler().WriteToken(token),
                userId = user.UserId,
                name = user.Name ?? "",
                email = user.Email ?? "",
                userType = user.UserType
            };
        }
    }

    /// <summary>Hides the order number in the payment page address. The key comes from server settings.</summary>
    public class OrderLink
    {
        private readonly byte[] _key;
        private readonly byte[] _iv;

        public OrderLink(IConfiguration config)
        {
            var secret = Encoding.UTF8.GetBytes(config["Jwt:Key"]!);
            _key = HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes("order-link-key"));
            _iv = HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes("order-link-iv"))[..16];
        }

        public string Encrypt(string plainText)
        {
            using var aes = Aes.Create();
            aes.Key = _key;
            var bytes = aes.EncryptCbc(Encoding.UTF8.GetBytes(plainText), _iv);
            return Convert.ToBase64String(bytes).Replace("+", "-").Replace("/", "_").TrimEnd('=');
        }

        public string Decrypt(string cipherText)
        {
            var text = cipherText.Replace("-", "+").Replace("_", "/");
            text = text.PadRight(text.Length + (4 - text.Length % 4) % 4, '=');

            using var aes = Aes.Create();
            aes.Key = _key;
            return Encoding.UTF8.GetString(aes.DecryptCbc(Convert.FromBase64String(text), _iv));
        }
    }
}
