using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ecoeex_Academy_Api.Data;
using Ecoeex_Academy_Api.Model;
using Ecoex_Academy_Api.Services.Academy;
using Ecoex_Academy_Api.Services.Access;

namespace Ecoex_Academy_Api.Services.Activity
{
    /// <summary>
    /// Writes to the activity log, filling in who is acting and from where.
    /// Writing never fails the caller: a problem is only reported in the server log.
    /// </summary>
    public sealed partial class ActivityLogger
    {
        /// <summary>Set in HttpContext.Items when the request already has its own entry.</summary>
        public const string Logged = "activity.logged";

        /// <summary>Inside a background job: the person whose request queued it.</summary>
        public static readonly AsyncLocal<string?> ScheduledBy = new();

        /// <summary>Inside a background job: the address that request came from.</summary>
        public static readonly AsyncLocal<string?> ScheduledFrom = new();

        private const int MaxValue = 2000;
        private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        private readonly IServiceScopeFactory _scopes;
        private readonly IHttpContextAccessor _http;
        private readonly IConfiguration _config;
        private readonly ILogger<ActivityLogger> _logger;

        public ActivityLogger(IServiceScopeFactory scopes, IHttpContextAccessor http, IConfiguration config, ILogger<ActivityLogger> logger)
        {
            _scopes = scopes;
            _http = http;
            _config = config;
            _logger = logger;
        }

        /// <summary>An entry for the current request or job.</summary>
        public ActivityLog New(string action, string module, bool success = true, string? detail = null)
        {
            var entry = new ActivityLog
            {
                OccurredAtUtc = DateTime.UtcNow,
                ActorType = "System",
                Action = action,
                Module = module,
                Success = success,
                Detail = detail
            };

            var context = _http.HttpContext;
            if (context == null)
            {
                entry.ActorEmail = ScheduledBy.Value;
                entry.IpAddress = ScheduledFrom.Value;
                return entry;
            }

            var user = context.User;
            var isAdmin = user.IsInRole("Admin");
            if (isAdmin || user.IsInRole(StudentTokens.Role))
            {
                entry.ActorType = isAdmin ? "Staff" : "Learner";
                entry.ActorId = int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
                entry.ActorEmail = user.FindFirstValue(ClaimTypes.Email);
                entry.RoleName = !isAdmin ? "User"
                    : context.Items.TryGetValue(typeof(AdminAccess), out var access) ? ((AdminAccess)access!).RoleName : null;
            }
            else
            {
                entry.ActorType = "Anonymous";
            }

            entry.IpAddress = ClientIp(context);
            return entry;
        }

        /// <summary>The address to keep with a job queued now.</summary>
        public string? CurrentAddress() => _http.HttpContext is { } context ? ClientIp(context) : ScheduledFrom.Value;

        public Task WriteAsync(string action, string module, bool success = true, string? detail = null) =>
            WriteAsync(New(action, module, success, detail));

        public async Task WriteAsync(params ActivityLog[] entries)
        {
            if (entries.Length == 0) return;

            try
            {
                foreach (var entry in entries)
                {
                    entry.ActorEmail = Cut(entry.ActorEmail, 190);
                    entry.RecordId = Cut(entry.RecordId, 100);
                    entry.Detail = Cut(entry.Detail == null ? null : Redact(entry.Detail), 500);
                }

                // Its own context: not part of the caller's transaction, and not logged itself.
                using var scope = _scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                db.tb_ActivityLog.AddRange(entries);
                await db.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Activity could not be logged: {Action} in {Module}", entries[0].Action, entries[0].Module);
            }
        }

        /// <summary>
        /// The visitor's address. The web app's server passes it on in X-Client-IP. That header is believed only
        /// when the call comes from the web app's own computer (loopback) or from an address listed in
        /// Academy:TrustedProxies; from anyone else it is ignored, so nobody can write a false address into the log.
        /// </summary>
        private string? ClientIp(HttpContext context)
        {
            var remote = context.Connection.RemoteIpAddress;
            if (remote != null && IsTrustedCaller(remote) &&
                IPAddress.TryParse(context.Request.Headers["X-Client-IP"].ToString(), out var forwarded))
            {
                return Text(forwarded);
            }

            return remote == null ? null : Text(remote);

            static string Text(IPAddress address) => Actual(address).ToString();
        }

        private bool IsTrustedCaller(IPAddress remote)
        {
            if (remote.IsIPv4MappedToIPv6) remote = remote.MapToIPv4();
            if (IPAddress.IsLoopback(remote)) return true;

            var listed = _config.GetSection("Academy:TrustedProxies").Get<string[]>() ?? Array.Empty<string>();
            return listed.Any(x => IPAddress.TryParse(x?.Trim(), out var ip) && ip.Equals(remote));
        }

        private static IPAddress Actual(IPAddress address)
        {
            if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
            if (!IPAddress.IsLoopback(address)) return address;

            // The adapter with a gateway is the one really on a network (not a virtual switch).
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .Select(n => n.GetIPProperties())
                .Where(p => p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork))
                .SelectMany(p => p.UnicastAddresses)
                .Select(u => u.Address)
                .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? address;
        }

        // ------------------------------------------------------------
        // What may be stored
        // ------------------------------------------------------------

        public static bool IsSecret(string name) =>
            name.Contains("Password", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Passcode", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Token", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Otp", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Secret", StringComparison.OrdinalIgnoreCase);

        // Passwords carried inside links (Zoom links have ?pwd=...) and signed tokens.
        [GeneratedRegex(@"([?&](pwd|passcode|password|token|otp|key|tk|preview)=)[^&\s""'<>]+", RegexOptions.IgnoreCase)]
        private static partial Regex SecretInLink();

        [GeneratedRegex(@"eyJ[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]+")]
        private static partial Regex SignedToken();

        public static string Redact(string text) => SignedToken().Replace(SecretInLink().Replace(text, "$1***"), "***");

        /// <summary>Field values as stored in OldValues and NewValues.</summary>
        public static string? Values(IReadOnlyDictionary<string, object?> values)
        {
            if (values.Count == 0) return null;

            var safe = values.ToDictionary(v => v.Key, v =>
                v.Value == null ? null
                : IsSecret(v.Key) ? "***"
                : v.Value is string text ? Cut(Redact(text), MaxValue)
                : v.Value is byte[] bytes ? $"{bytes.Length} bytes"
                : v.Value);

            return JsonSerializer.Serialize(safe, Json);
        }

        private static string? Cut(string? text, int length) =>
            text == null || text.Length <= length ? text : text[..(length - 1)] + "…";
    }
}
