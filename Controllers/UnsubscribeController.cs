using Ecoeex_Academy_Api.Data;
using Ecoex_Academy_Api.Model;
using Ecoex_Academy_Api.Services.Mailing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Net;

namespace Ecoex_Academy_Api.Controllers
{
    /// <summary>
    /// The page behind "Unsubscribe" in a mail. The link is signed, so only the address it was sent to can be
    /// stopped. Opening it changes nothing (mail scanners open links); the button does.
    /// </summary>
    [ApiController]
    [Route("api/unsubscribe")]
    [AllowAnonymous]
    public class UnsubscribeController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly EmailFooterService _footers;

        public UnsubscribeController(AppDbContext context, EmailFooterService footers)
        {
            _context = context;
            _footers = footers;
        }

        [HttpGet]
        public ContentResult Ask([FromQuery] string? e, [FromQuery] string? tk)
        {
            if (!Valid(e, tk)) return Page("This link is not valid", "Please use the Unsubscribe link in the mail you received.", 400);
            return Page("Unsubscribe", $"Stop webinar invitations to <b>{WebUtility.HtmlEncode(e)}</b>?"
                + "<form method=\"post\" action=\"\">"
                + $"<input type=\"hidden\" name=\"e\" value=\"{WebUtility.HtmlEncode(e)}\"><input type=\"hidden\" name=\"tk\" value=\"{WebUtility.HtmlEncode(tk)}\">"
                + "<button type=\"submit\">Unsubscribe</button></form>", 200);
        }

        [HttpPost]
        public async Task<ContentResult> Stop([FromForm] string? e, [FromForm] string? tk)
        {
            if (!Valid(e, tk)) return Page("This link is not valid", "Please use the Unsubscribe link in the mail you received.", 400);

            var email = e!.Trim();
            if (!await _context.tb_EmailUnsubscribes.AnyAsync(x => x.Email == email))
            {
                _context.tb_EmailUnsubscribes.Add(new EmailUnsubscribe
                {
                    Email = email,
                    UnsubscribedAt = DateTime.UtcNow,
                    IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString()
                });
                await _context.SaveChangesAsync();
            }
            return Page("You are unsubscribed", "You will not get webinar invitations any more. Mails about your account, orders, courses and certificates will still reach you.", 200);
        }

        private bool Valid(string? email, string? token) =>
            !string.IsNullOrWhiteSpace(email) && email.Length <= 256 && !string.IsNullOrEmpty(token) && _footers.TokenMatches(email, token);

        private static ContentResult Page(string title, string inside, int status) => new()
        {
            StatusCode = status,
            ContentType = "text/html; charset=utf-8",
            Content = "<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">"
                + $"<meta name=\"robots\" content=\"noindex\"><title>{title}</title><style>body{{margin:0;padding:24px;background:#e9eef2;font-family:Arial,sans-serif;color:#1f2933}}"
                + "main{max-width:420px;margin:48px auto;background:#fff;border-radius:12px;padding:28px;text-align:center;line-height:1.6}"
                + "button{margin-top:18px;background:#4C9A2A;color:#fff;border:0;border-radius:6px;padding:12px 28px;font-size:15px;font-weight:bold;cursor:pointer}</style></head>"
                + $"<body><main><h2>{title}</h2><div>{inside}</div></main></body></html>"
        };
    }
}
