using Ecoeex_Academy_Api.Data;
using Ecoex_Academy_Api.Model;
using Ecoex_Academy_Api.Services.Access;
using Ecoex_Academy_Api.Services.Activity;
using Ecoex_Academy_Api.Services.Admin;
using Ecoex_Academy_Api.Services.Mailing;
using Hangfire;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Net.Mail;
using System.Security.Claims;

namespace Ecoex_Academy_Api.Controllers.Admin
{
    [ApiController]
    [Route("api/admin/webinars")]
    [Authorize(Roles = "Admin")]
    public class AdminWebinarsController : ControllerBase
    {
        private const long MaxBodyBytes = 2 * 1024 * 1024;
        private static readonly string[] Kinds = { "to", "cc", "bcc" };

        private readonly AppDbContext _context;
        private readonly IBackgroundJobClient _jobs;
        private readonly ActivityLogger _log;

        private readonly EmailImages _images;
        private readonly EmailFooterService _footers;

        public AdminWebinarsController(AppDbContext context, IBackgroundJobClient jobs, ActivityLogger log,
            EmailImages images, EmailFooterService footers)
        {
            _images = images;
            _footers = footers;
            _context = context;
            _jobs = jobs;
            _log = log;
        }

        /// <summary>The add and edit form. When editing, a file left out keeps what is already saved.</summary>
        public class WebinarForm
        {
            public string? Subject { get; set; }
            public string? SenderName { get; set; }
            public string? ZoomLink { get; set; }
            public string? MeetingId { get; set; }
            public string? Passcode { get; set; }
            public DateTime? WebinarDate { get; set; }
            /// <summary>One sheet with the To, CC and BCC columns.</summary>
            public IFormFile? Emails { get; set; }
            public IFormFile? Body { get; set; }
            /// <summary>The blocks of the mail as JSON, in their order. Left out, the saved ones are kept.</summary>
            public string? Blocks { get; set; }
        }

        private static readonly ExcelColumn[] Columns =
        {
            new("to_email_id", true, "To address. One in each row.", "asha@example.com"),
            new("cc_email_id", false, "CC address (optional). One in each row.", "ravi@example.com"),
            new("bcc_email_id", false, "BCC address (optional). One in each row.", "meena@example.com")
        };

        private BadRequestObjectResult Invalid(string message) => BadRequest(new { message });

        [Permit("webinars.view")]
        [HttpGet]
        public async Task<IActionResult> List()
        {
            var items = await _context.tb_Webinars.AsNoTracking()
                .OrderByDescending(w => w.WebinarId)
                .Select(w => new
                {
                    w.WebinarId,
                    w.Subject,
                    w.WebinarDate,
                    w.Status,
                    w.SentAt,
                    w.Response,
                    ToCount = w.Recipients.Count(r => r.Kind == "to"),
                    CcCount = w.Recipients.Count(r => r.Kind == "cc"),
                    BccCount = w.Recipients.Count(r => r.Kind == "bcc"),
                    SentCount = w.Recipients.Count(r => r.Status == WebinarStatus.Sent),
                    Total = w.Recipients.Count
                })
                .ToListAsync();

            return Ok(items.Select(w => new
            {
                w.WebinarId,
                w.Subject,
                w.WebinarDate,
                w.Status,
                SentAt = Utc(w.SentAt),
                w.Response,
                w.ToCount,
                w.CcCount,
                w.BccCount,
                w.SentCount,
                NotSentCount = w.Total - w.SentCount
            }));
        }

        [Permit("webinars.view")]
        [HttpGet("{id:int}")]
        public async Task<IActionResult> Get(int id)
        {
            var w = await _context.tb_Webinars.AsNoTracking().Include(x => x.Recipients).FirstOrDefaultAsync(x => x.WebinarId == id);
            if (w == null) return NotFound(new { message = "BulkMail not found." });

            return Ok(new
            {
                w.WebinarId,
                w.Subject,
                w.SenderName,
                w.ZoomLink,
                w.MeetingId,
                w.Passcode,
                w.WebinarDate,
                w.BodyFileName,
                w.Status,
                SentAt = Utc(w.SentAt),
                w.Response,
                w.BodyBlocks,
                PreviewHtml = await MailPreviewAsync(w),
                // Set only for a page saved before pages were prepared for email; the admin page then prepares it.
                UnpreparedBody = WebinarPage.HasScripts(w.BodyHtml) ? w.BodyHtml : null,
                Recipients = w.Recipients
                    .OrderBy(r => Array.IndexOf(Kinds, r.Kind)).ThenBy(r => r.Email)
                    .Select(r => new { r.Email, r.Kind, r.Status, SentAt = Utc(r.SentAt) })
            });
        }

        public sealed class PreviewRequest
        {
            public int? WebinarId { get; set; }
            /// <summary>A newly chosen page; left out, the saved one is used.</summary>
            public string? PageHtml { get; set; }
            public string? Blocks { get; set; }
            public string? ZoomLink { get; set; }
            public string? MeetingId { get; set; }
            public string? Passcode { get; set; }
            public DateTime? WebinarDate { get; set; }
        }

        /// <summary>How the mail being written will look, built the same way as the mail that is sent.</summary>
        [Permit("webinars.add", "webinars.edit")]
        [HttpPost("preview")]
        [RequestSizeLimit(8 * 1024 * 1024)]
        public async Task<IActionResult> Preview(PreviewRequest request)
        {
            var page = request.PageHtml;
            if (page == null && request.WebinarId != null)
                page = await _context.tb_Webinars.Where(w => w.WebinarId == request.WebinarId).Select(w => w.BodyHtml).FirstOrDefaultAsync();

            var draft = new Webinar
            {
                BodyHtml = page ?? "",
                BodyBlocks = request.Blocks,
                ZoomLink = request.ZoomLink ?? "",
                MeetingId = request.MeetingId ?? "",
                Passcode = request.Passcode ?? "",
                WebinarDate = request.WebinarDate ?? default
            };
            var footer = await _footers.ReadAsync();
            return Ok(new { html = await MailPreviewAsync(draft), baseUrl = _footers.BaseUrl(footer?.BaseUrl), hasFooter = footer != null, pageCta = PageCta.Find(page ?? "") != null });
        }

        private async Task<string> MailPreviewAsync(Webinar webinar)
        {
            var footer = await _footers.ReadAsync();
            var baseUrl = _footers.BaseUrl(footer?.BaseUrl);
            var html = WebinarPage.ForMail(webinar, baseUrl);
            return footer == null ? html : EmailFooterHtml.AddTo(html, EmailFooterHtml.Render(footer, baseUrl, "#"));
        }

        public sealed class PreparedBody
        {
            public string? Html { get; set; }
        }

        /// <summary>
        /// Stores the mail layout of a page saved before pages were prepared for email. It does nothing for any
        /// other webinar, and the addresses and their statuses are not touched.
        /// </summary>
        [Permit("webinars.edit")]
        [HttpPut("{id:int}/prepared-body")]
        public async Task<IActionResult> SavePreparedBody(int id, [FromBody] PreparedBody prepared)
        {
            using var hold = await AdminSaveLock.EnterAsync();
            var webinar = await _context.tb_Webinars.FirstOrDefaultAsync(w => w.WebinarId == id);
            if (webinar == null) return NotFound(new { message = "BulkMail not found." });
            if (Busy(webinar) || !WebinarPage.HasScripts(webinar.BodyHtml)) return Ok(new { message = "Nothing to prepare." });

            var html = prepared.Html ?? "";
            if (string.IsNullOrWhiteSpace(html) || WebinarPage.HasScripts(html) || System.Text.Encoding.UTF8.GetByteCount(html) > MaxBodyBytes)
                return Invalid("This page could not be prepared for email.");

            webinar.BodyHtml = html;
            webinar.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            return Ok(new { message = "Mail layout saved." });
        }

        [Permit("webinars.add", "webinars.edit")]
        [HttpGet("template")]
        public IActionResult Template() =>
            File(ExcelSheet.Template("emails", Columns, "The three columns are separate lists: a row does not have to fill all of them."),
                ExcelSheet.ContentType, "bulkmail-emails-sample.xlsx");

        [Permit("webinars.add")]
        [HttpPost]
        [RequestSizeLimit(8 * 1024 * 1024)]
        public async Task<IActionResult> Create([FromForm] WebinarForm form)
        {
            var webinar = new Webinar
            {
                CreatedBy = User.FindFirstValue(ClaimTypes.Email) ?? User.Identity?.Name ?? "Admin",
                CreatedAt = DateTime.UtcNow
            };
            return await SaveAsync(webinar, form, isNew: true);
        }

        [Permit("webinars.edit")]
        [HttpPut("{id:int}")]
        [RequestSizeLimit(8 * 1024 * 1024)]
        public async Task<IActionResult> Update(int id, [FromForm] WebinarForm form)
        {
            using var hold = await AdminSaveLock.EnterAsync();
            var webinar = await _context.tb_Webinars.Include(w => w.Recipients).FirstOrDefaultAsync(w => w.WebinarId == id);
            if (webinar == null) return NotFound(new { message = "BulkMail not found." });
            if (Busy(webinar)) return Conflict(new { message = "This mail is being sent. Try again in a moment." });
            return await SaveAsync(webinar, form, isNew: false);
        }

        [Permit("webinars.delete")]
        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id)
        {
            using var hold = await AdminSaveLock.EnterAsync();
            var webinar = await _context.tb_Webinars.FirstOrDefaultAsync(w => w.WebinarId == id);
            if (webinar == null) return NotFound(new { message = "BulkMail not found." });
            if (Busy(webinar)) return Conflict(new { message = "This mail is being sent. Try again in a moment." });

            // The addresses go with it (the database removes them).
            var recipients = await _context.tb_WebinarRecipients.AsNoTracking().Where(r => r.WebinarId == id).ToListAsync();
            RecycleBin.Keep(_context, RecycleBin.BulkMail, id, webinar.Subject, User.FindFirstValue(ClaimTypes.Email),
                new object[] { webinar }.Concat(recipients));
            _context.tb_Webinars.Remove(webinar);
            await _context.SaveChangesAsync();
            return Ok(new { message = "Mail moved to the Recycle Bin." });
        }

        public sealed class TestRequest
        {
            public string? Email { get; set; }
        }

        /// <summary>The same mail to one address only, to check it first. Sending a test is never required.</summary>
        [Permit("webinars.send")]
        [HttpPost("{id:int}/test")]
        public async Task<IActionResult> SendTest(int id, [FromBody] TestRequest request, [FromServices] IConfiguration config)
        {
            var email = (request.Email ?? "").Trim();
            if (!IsEmail(email)) return Invalid("Enter a valid email address for the test.");

            var webinar = await _context.tb_Webinars.AsNoTracking().FirstOrDefaultAsync(w => w.WebinarId == id);
            if (webinar == null) return NotFound(new { message = "BulkMail not found." });
            if (await _context.tb_EmailUnsubscribes.AnyAsync(u => u.Email == email))
                return Invalid("This address has unsubscribed, so no mail is sent to it. Use another one.");

            var baseUrl = _footers.BaseUrl((await _footers.ReadAsync())?.BaseUrl);
            try
            {
                await new WebinarMailer(_context, config).SendTestAsync(webinar, email, baseUrl);
            }
            catch (SmtpException ex)
            {
                return Invalid($"The test mail could not be sent. {ex.Message}");
            }
            return Ok(new { message = $"Test mail sent to {email}." });
        }

        private static bool IsEmail(string email) =>
            email.Length is > 0 and <= 256 && MailAddress.TryCreate(email, out var parsed) && parsed.Address == email && parsed.Host.Contains('.');

        /// <summary>resend=true is needed to send a mail that has already gone out.</summary>
        [Permit("webinars.send")]
        [HttpPost("{id:int}/send")]
        public async Task<IActionResult> Send(int id, [FromQuery] bool resend = false)
        {
            using var hold = await AdminSaveLock.EnterAsync();
            var webinar = await _context.tb_Webinars.Include(w => w.Recipients).FirstOrDefaultAsync(w => w.WebinarId == id);
            if (webinar == null) return NotFound(new { message = "BulkMail not found." });
            if (Busy(webinar)) return Conflict(new { message = "This mail is already being sent." });
            if (webinar.Status == WebinarStatus.Sent && !resend) return Conflict(new { message = "This mail has already been sent." });
            if (!webinar.Recipients.Any(r => r.Kind == "to")) return Invalid("Upload the email sheet first.");

            // After a full send, "send again" starts over. Otherwise only those who have not had it are mailed.
            var again = webinar.Status == WebinarStatus.Sent;
            var count = 0;
            foreach (var person in webinar.Recipients.Where(r => again || r.Status != WebinarStatus.Sent))
            {
                person.Status = WebinarStatus.NotSent;
                person.SentAt = null;
                count++;
            }

            // Addresses that have unsubscribed are not mailed.
            var emails = webinar.Recipients.Select(r => r.Email).ToList();
            var stopped = (await _context.tb_EmailUnsubscribes.Where(u => emails.Contains(u.Email)).Select(u => u.Email).ToListAsync())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var person in webinar.Recipients.Where(r => r.Status == WebinarStatus.NotSent && stopped.Contains(r.Email)))
            {
                person.Status = WebinarStatus.Unsubscribed;
                count--;
            }

            webinar.Status = count == 0 ? WebinarStatus.Sent : WebinarStatus.Sending;
            webinar.Response = null;
            webinar.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            if (count == 0) return Ok(new { message = "There is nobody to send to: every address already has this mail or has unsubscribed." });

            var baseUrl = _footers.BaseUrl((await _footers.ReadAsync())?.BaseUrl);
            _jobs.Enqueue<WebinarMailer>(mailer => mailer.SendAsync(id, baseUrl));
            return Ok(new { message = $"Sending {count} mail(s), one at a time." });
        }

        // A send that has not finished in 15 minutes is taken as lost.
        private static bool Busy(Webinar w) => w.Status == WebinarStatus.Sending && w.UpdatedAt > DateTime.UtcNow.AddMinutes(-15);

        private static DateTime? Utc(DateTime? value) => value == null ? null : DateTime.SpecifyKind(value.Value, DateTimeKind.Utc);

        private async Task<IActionResult> SaveAsync(Webinar webinar, WebinarForm form, bool isNew)
        {
            var subject = (form.Subject ?? "").Trim();
            var sender = (form.SenderName ?? "").Trim();
            var link = (form.ZoomLink ?? "").Trim();
            var meeting = (form.MeetingId ?? "").Trim();
            var passcode = (form.Passcode ?? "").Trim();

            if (subject.Length is 0 or > 200 || subject.Any(char.IsControl)) return Invalid("Enter a subject of up to 200 characters.");
            // These characters would break the From line of the mail.
            if (sender.Length is 0 or > 100 || sender.Any(c => char.IsControl(c) || c is '"' or '<' or '>' or '\\'))
                return Invalid("Enter a sender name of up to 100 characters, without quotes or < >.");
            // All four are optional; one that is filled in must be right.
            if (link.Length > 0 && (link.Length > 1000 || !Uri.TryCreate(link, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)))
                return Invalid("Enter the full Zoom link, starting with https://, or leave it empty.");
            if (meeting.Length > 50) return Invalid("The Meeting ID can be up to 50 characters.");
            if (passcode.Length > 50) return Invalid("The passcode can be up to 50 characters.");
            if (form.WebinarDate is { Year: < 2000 or > 2100 }) return Invalid("Choose a valid webinar date and time, or leave it empty.");
            // No date is kept as the smallest date, which is never shown.
            var date = form.WebinarDate ?? default;

            // The mail body: the uploaded page, and images and buttons around it.
            List<EmailBlock>? blocks;
            if (form.Blocks == null) blocks = EmailBlocks.Read(webinar.BodyBlocks);
            else
            {
                blocks = EmailBlocks.Read(form.Blocks);
                if (blocks == null) return Invalid("The mail content could not be read.");
                var problem = EmailBlocks.Validate(blocks, _images.Exists);
                if (problem != null) return Invalid(problem);
                if (blocks.Count == 0) return Invalid("Add the mail content: an .html file, an image or a button.");
            }
            var hasPage = blocks == null || blocks.Any(b => b.Type == "page");

            var body = webinar.BodyHtml;
            var bodyName = webinar.BodyFileName;
            if (form.Body != null)
            {
                var extension = Path.GetExtension(form.Body.FileName).ToLowerInvariant();
                if (extension is not ".html" and not ".htm") return Invalid("The mail body must be an .html file.");
                if (form.Body.Length == 0 || form.Body.Length > MaxBodyBytes) return Invalid("The HTML file, with its pictures, must be between 1 byte and 2 MB.");
                using var reader = new StreamReader(form.Body.OpenReadStream());
                body = await reader.ReadToEndAsync();
                bodyName = Path.GetFileName(form.Body.FileName);
                if (bodyName.Length > 200) bodyName = bodyName[^200..];
            }
            if (!hasPage) (body, bodyName) = ("", "");
            else if (string.IsNullOrWhiteSpace(body)) return Invalid(blocks == null ? "Upload the mail body as an .html file." : "Choose the .html file, or remove the HTML page block.");

            // The addresses: an uploaded sheet replaces all three lists, and an address is kept in one list only.
            var wanted = new Dictionary<string, (string Email, string Kind)>(StringComparer.OrdinalIgnoreCase);
            var duplicates = 0;
            var uploaded = form.Emails != null;
            IEnumerable<(string Email, string Kind)> addresses;
            if (form.Emails != null)
            {
                var (list, error) = ReadSheet(form.Emails);
                if (error != null) return Invalid(error);
                addresses = list;
            }
            else addresses = webinar.Recipients.Select(r => (r.Email, r.Kind)).ToList();

            foreach (var (email, kind) in addresses.OrderBy(a => Array.IndexOf(Kinds, a.Kind)))
                if (!wanted.TryAdd(email, (email, kind))) duplicates++;
            if (!wanted.Values.Any(w => w.Kind == "to")) return Invalid("Upload a sheet with at least one address in to_email_id.");

            webinar.Subject = subject;
            webinar.SenderName = sender;
            webinar.ZoomLink = link;
            webinar.MeetingId = meeting;
            webinar.Passcode = passcode;
            webinar.WebinarDate = date;
            webinar.BodyHtml = body;
            webinar.BodyBlocks = blocks == null ? null : EmailBlocks.Write(blocks);
            webinar.BodyFileName = bodyName;
            webinar.UpdatedAt = DateTime.UtcNow;

            // Addresses that stay keep their sent status.
            var added = false;
            foreach (var row in webinar.Recipients.ToList())
            {
                if (wanted.Remove(row.Email, out var keep)) row.Kind = keep.Kind;
                else webinar.Recipients.Remove(row);
            }
            foreach (var (email, kind) in wanted.Values)
            {
                webinar.Recipients.Add(new WebinarRecipient { Email = email, Kind = kind });
                added = true;
            }
            if (isNew || added)
            {
                webinar.Status = WebinarStatus.NotSent;
                webinar.SentAt = null;
                webinar.Response = null;
            }
            if (isNew) _context.tb_Webinars.Add(webinar);
            await _context.SaveChangesAsync();

            // One line for the lists, not one for every address.
            if (uploaded)
            {
                var counts = string.Join(", ", Kinds.Select(k => $"{webinar.Recipients.Count(r => r.Kind == k)} {k.ToUpperInvariant()}"));
                var entry = _log.New("Upload", "webinars", detail: $"BulkMail address lists: {counts}");
                entry.RecordType = "Webinar";
                entry.RecordId = webinar.WebinarId.ToString();
                await _log.WriteAsync(entry);
            }

            var note = duplicates > 0 ? $" {duplicates} repeated address(es) were left out." : "";
            return Ok(new { webinarId = webinar.WebinarId, message = "BulkMail saved." + note });
        }

        private static (List<(string Email, string Kind)> Addresses, string? Error) ReadSheet(IFormFile file)
        {
            var (rows, error) = ExcelSheet.Read(file, Columns);
            if (error != null) return (new(), error);

            var addresses = new List<(string Email, string Kind)>();
            var bad = new List<string>();
            foreach (var row in rows)
            {
                for (var i = 0; i < Kinds.Length; i++)
                {
                    var email = row[Columns[i].Name].Trim();
                    if (email.Length == 0) continue;
                    if (IsEmail(email))
                        addresses.Add((email, Kinds[i]));
                    else bad.Add($"row {row.Number} ({Columns[i].Name})");
                }
            }
            return bad.Count == 0
                ? (addresses, null)
                : (new(), $"Not a valid email address in {string.Join(", ", bad.Take(10))}{(bad.Count > 10 ? " and more" : "")}. Nothing was saved.");
        }
    }
}
