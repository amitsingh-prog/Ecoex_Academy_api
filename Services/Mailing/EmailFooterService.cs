using Ecoeex_Academy_Api.Data;
using Ecoex_Academy_Api.Model;
using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Ecoex_Academy_Api.Services.Mailing
{
    /// <summary>
    /// Adds the saved footer to every mail on its way out. It never stops a mail: if anything goes wrong the
    /// mail is sent as it was.
    /// </summary>
    public sealed class EmailFooterService
    {
        /// <summary>Inside a webinar job: the API address of the request that started it.</summary>
        public static readonly AsyncLocal<string?> JobBaseUrl = new();

        private readonly IServiceScopeFactory _scopes;
        private readonly IWebHostEnvironment _environment;
        private readonly IConfiguration _config;
        private readonly IHttpContextAccessor _http;
        private readonly ILogger<EmailFooterService> _logger;

        public EmailFooterService(IServiceScopeFactory scopes, IWebHostEnvironment environment, IConfiguration config,
            IHttpContextAccessor http, ILogger<EmailFooterService> logger)
        {
            _scopes = scopes;
            _environment = environment;
            _config = config;
            _http = http;
            _logger = logger;
        }

        public string? RequestBaseUrl()
        {
            var request = _http.HttpContext?.Request;
            return request == null ? null : $"{request.Scheme}://{request.Host}{request.PathBase}";
        }

        /// <summary>
        /// The address pictures and the unsubscribe link start with: "Email:PublicBaseUrl" when set, else the
        /// one saved with the footer by a signed-in admin, else the address this request came to. The saved one
        /// comes before the request's so that a stranger's request cannot choose the links in a mail.
        /// </summary>
        public string BaseUrl(string? saved)
        {
            var set = _config["Email:PublicBaseUrl"];
            var url = !string.IsNullOrWhiteSpace(set) ? set
                : !string.IsNullOrWhiteSpace(saved) ? saved
                : RequestBaseUrl() ?? JobBaseUrl.Value ?? "";
            return url.TrimEnd('/');
        }

        /// <summary>The saved footer, or the default one while none is saved.</summary>
        public async Task<EmailFooter> ReadAsync() => (await ReadSavedAsync()).Saved ?? EmailFooter.Default();

        private async Task<(EmailFooter? Saved, bool Failed)> ReadSavedAsync()
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                return (await db.tb_EmailFooter.AsNoTracking().FirstOrDefaultAsync(f => f.Id == 1), false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "The email footer could not be read (has db/email_footer.sql been run?)");
                return (null, true);
            }
        }

        public string Token(string email)
        {
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(_config["Jwt:Key"]!));
            var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes("unsubscribe:" + email.Trim().ToLowerInvariant()));
            return Convert.ToBase64String(hash).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        public bool TokenMatches(string email, string token) =>
            CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Token(email)), Encoding.UTF8.GetBytes(token));

        private string UnsubscribeUrl(string baseUrl, string email) =>
            $"{baseUrl}/api/unsubscribe?e={Uri.EscapeDataString(email)}&tk={Token(email)}";

        public async Task ApplyAsync(MailMessage message)
        {
            try
            {
                var view = message.AlternateViews.FirstOrDefault(v => v.ContentType.MediaType == "text/html");
                string? html = null;
                if (view != null)
                {
                    view.ContentStream.Position = 0;
                    using var reader = new StreamReader(view.ContentStream, Encoding.UTF8, true, 4096, leaveOpen: true);
                    html = await reader.ReadToEndAsync();
                    view.ContentStream.Position = 0;
                }
                else if (message.IsBodyHtml) html = message.Body;
                if (html == null) return;

                var (saved, failed) = await ReadSavedAsync();
                var footer = saved ?? EmailFooter.Default();

                // Only an address from the settings or from a signed-in admin goes into a mail. With neither, the
                // pictures travel inside the mail and there is no unsubscribe link: a stranger's request must not
                // choose where a mail's links go.
                var trusted = !string.IsNullOrWhiteSpace(_config["Email:PublicBaseUrl"]) || !string.IsNullOrWhiteSpace(saved?.BaseUrl)
                    || _http.HttpContext?.User.IsInRole("Admin") == true || JobBaseUrl.Value != null;
                var baseUrl = trusted ? BaseUrl(saved?.BaseUrl) : "http://localhost";

                var only = message.To.Count == 1 && message.CC.Count == 0 && message.Bcc.Count == 0 ? message.To[0].Address : null;
                // Without its table the unsubscribe page could not save the request.
                var unsubscribe = only == null || !trusted || failed ? null : UnsubscribeUrl(baseUrl, only);
                html = EmailFooterHtml.AddTo(html, EmailFooterHtml.Render(footer, baseUrl, unsubscribe));

                // A mail app cannot fetch pictures from this computer, so those are sent inside the mail.
                var pictures = new List<LinkedResource>();
                if (baseUrl.Length > 0 && !IsPublic(baseUrl)) html = Embed(html, baseUrl, pictures);
                if (view == null && pictures.Count == 0)
                {
                    message.Body = html;
                    return;
                }

                var next = AlternateView.CreateAlternateViewFromString(html, Encoding.UTF8, "text/html");
                if (view != null)
                {
                    foreach (var resource in view.LinkedResources.ToList()) next.LinkedResources.Add(resource);
                    view.LinkedResources.Clear();
                    message.AlternateViews.Remove(view);
                }
                else
                {
                    message.Body = null;
                    message.IsBodyHtml = false;
                }
                foreach (var picture in pictures) next.LinkedResources.Add(picture);
                message.AlternateViews.Add(next);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "The email footer could not be added");
            }
        }

        public static bool IsPublic(string baseUrl)
        {
            if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return false;
            if (uri.IsLoopback) return false;
            if (!IPAddress.TryParse(uri.Host, out var ip)) return uri.Host.Contains('.');
            var b = ip.GetAddressBytes();
            return !(b.Length == 4 && (b[0] == 10 || (b[0] == 192 && b[1] == 168) || (b[0] == 172 && b[1] is >= 16 and <= 31)));
        }

        private string Embed(string html, string baseUrl, List<LinkedResource> pictures)
        {
            var root = _environment.WebRootPath ?? Path.Combine(_environment.ContentRootPath, "wwwroot");
            var ids = new Dictionary<string, string>(StringComparer.Ordinal);
            var source = new Regex($@"src=""{Regex.Escape(baseUrl)}(/(?:(?:uploads/email|images/social)/[A-Za-z0-9_-]+|images/ecoex-logo)\.(png|jpg|gif))""");
            return source.Replace(html, m =>
            {
                var path = m.Groups[1].Value;
                if (!ids.TryGetValue(path, out var id))
                {
                    var file = Path.Combine(root, path.TrimStart('/'));
                    if (!File.Exists(file)) return m.Value;
                    id = ids[path] = $"site{ids.Count + 1}";
                    var type = m.Groups[2].Value == "jpg" ? "image/jpeg" : "image/" + m.Groups[2].Value;
                    pictures.Add(new LinkedResource(new MemoryStream(File.ReadAllBytes(file)), type) { ContentId = id });
                }
                return $"src=\"cid:{id}\"";
            });
        }
    }
}
