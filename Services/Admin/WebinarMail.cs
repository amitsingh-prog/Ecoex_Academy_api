using Ecoeex_Academy_Api.Data;
using Ecoeex_Academy_Api.Services;
using Ecoex_Academy_Api.Model;
using Ecoex_Academy_Api.Services.Mailing;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Net.Mail;
using System.Net.Mime;
using System.Text;

namespace Ecoex_Academy_Api.Services.Admin
{
    /// <summary>Sends a webinar mail in the background: a separate mail for each address, one after another.</summary>
    public class WebinarMailer
    {
        private readonly AppDbContext _context;
        private readonly IConfiguration _config;

        public WebinarMailer(AppDbContext context, IConfiguration config)
        {
            _context = context;
            _config = config;
        }

        /// <summary>
        /// Sends the same mail to one address, to check it before it goes to everyone. The saved addresses and
        /// their statuses are not touched.
        /// </summary>
        public async Task SendTestAsync(Webinar webinar, string email, string baseUrl)
        {
            var (html, pictures) = WebinarPage.TakeOutPictures(WebinarPage.ForMail(webinar, baseUrl));
            using var smtp = NewClient();
            using var message = Message(webinar, email, html,
                pictures.Select(p => new LinkedResource(new MemoryStream(p.Bytes), p.Type) { ContentId = p.Id }));
            await smtp.DeliverAsync(message, _config);
        }

        private SmtpClient NewClient() => new()
        {
            Host = _config["Smtp:Host"]!,
            Port = _config.GetValue<int>("Smtp:Port", 587),
            EnableSsl = _config.GetValue<bool>("Smtp:EnableSsl", true),
            DeliveryMethod = SmtpDeliveryMethod.Network,
            UseDefaultCredentials = false,
            Credentials = new NetworkCredential(_config["Smtp:UserName"], _config["Smtp:BrevoKey"])
        };

        private static MailMessage Message(Webinar webinar, string email, string html, IEnumerable<LinkedResource> pictures)
        {
            var message = new MailMessage
            {
                // The address stays the same; only the name is chosen for each mail.
                From = new MailAddress("info@ecoex.market", string.IsNullOrWhiteSpace(webinar.SenderName) ? "Ecoex Academy" : webinar.SenderName),
                Subject = webinar.Subject
            };
            message.To.Add(new MailAddress(email));

            var view = AlternateView.CreateAlternateViewFromString(html, Encoding.UTF8, MediaTypeNames.Text.Html);
            foreach (var picture in pictures) view.LinkedResources.Add(picture);
            message.AlternateViews.Add(view);
            return message;
        }

        /// <summary>
        /// Background job. It takes the addresses still marked "Not sent", so running it again after a stop
        /// does not mail anyone twice.
        /// </summary>
        [AutomaticRetry(Attempts = 0)]
        public async Task SendAsync(int webinarId, string baseUrl)
        {
            // The footer of each mail is built with the same address as the body.
            EmailFooterService.JobBaseUrl.Value = baseUrl;

            var webinar = await _context.tb_Webinars.FirstOrDefaultAsync(w => w.WebinarId == webinarId);
            if (webinar == null || webinar.Status != WebinarStatus.Sending) return;

            var waiting = await _context.tb_WebinarRecipients.AsNoTracking()
                .Where(r => r.WebinarId == webinarId && r.Status == WebinarStatus.NotSent)
                .OrderBy(r => r.RecipientId)
                .ToListAsync();

            // Anyone who has unsubscribed since the send was asked for is left out.
            var emails = waiting.Select(r => r.Email).ToList();
            var stopped = (await _context.tb_EmailUnsubscribes.Where(u => emails.Contains(u.Email)).Select(u => u.Email).ToListAsync())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var person in waiting.Where(p => stopped.Contains(p.Email)).ToList())
            {
                await _context.tb_WebinarRecipients.Where(r => r.RecipientId == person.RecipientId)
                    .ExecuteUpdateAsync(set => set.SetProperty(r => r.Status, WebinarStatus.Unsubscribed));
                waiting.Remove(person);
            }

            var (html, pictures) = WebinarPage.TakeOutPictures(WebinarPage.ForMail(webinar, baseUrl));

            using var smtp = NewClient();

            string? lastError = null;
            foreach (var person in waiting)
            {
                var sent = false;
                try
                {
                    using var message = Message(webinar, person.Email, html,
                        pictures.Select(p => new LinkedResource(new MemoryStream(p.Bytes), p.Type) { ContentId = p.Id }));
                    await smtp.DeliverAsync(message, _config);
                    sent = true;
                }
                catch (Exception ex)
                {
                    lastError = ex.Message;
                }

                // Written at once, past the change log: the mail itself is already recorded there.
                var status = sent ? WebinarStatus.Sent : WebinarStatus.Failed;
                DateTime? at = sent ? DateTime.UtcNow : null;
                await _context.tb_WebinarRecipients.Where(r => r.RecipientId == person.RecipientId)
                    .ExecuteUpdateAsync(set => set.SetProperty(r => r.Status, status).SetProperty(r => r.SentAt, at));
                // Shows the job is still working, so it cannot be started a second time.
                await _context.tb_Webinars.Where(w => w.WebinarId == webinarId)
                    .ExecuteUpdateAsync(set => set.SetProperty(w => w.UpdatedAt, DateTime.UtcNow));
            }

            var missed = await _context.tb_WebinarRecipients.CountAsync(r => r.WebinarId == webinarId && r.Status != WebinarStatus.Sent && r.Status != WebinarStatus.Unsubscribed);
            var response = missed == 0 ? null : $"{missed} address(es) could not be sent. {lastError}".Trim();
            webinar.Status = missed == 0 ? WebinarStatus.Sent : WebinarStatus.Failed;
            webinar.SentAt = DateTime.UtcNow;
            webinar.Response = response is { Length: > 1000 } ? response[..1000] : response;
            webinar.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
        }
    }
}
