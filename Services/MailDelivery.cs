using Ecoex_Academy_Api.Services.Activity;
using Ecoex_Academy_Api.Services.Mailing;
using System.Net.Mail;

namespace Ecoeex_Academy_Api.Services
{
    public static class MailDelivery
    {
        // When "Email:PickupDirectory" is set, mail is written there as .eml files and never sent.
        /// <summary>Set at startup. Recipient and subject are logged, never the body.</summary>
        public static ActivityLogger? Activity { get; set; }

        /// <summary>Set at startup. Every mail goes through here, so every mail gets the footer.</summary>
        public static EmailFooterService? Footer { get; set; }

        public static async Task DeliverAsync(this SmtpClient smtp, MailMessage message, IConfiguration config)
        {
            if (Footer != null) await Footer.ApplyAsync(message);

            var folder = config["Email:PickupDirectory"];
            if (!string.IsNullOrWhiteSpace(folder))
            {
                Directory.CreateDirectory(folder);
                smtp.EnableSsl = false;
                smtp.DeliveryMethod = SmtpDeliveryMethod.SpecifiedPickupDirectory;
                smtp.PickupDirectoryLocation = Path.GetFullPath(folder);
            }

            var detail = $"To {string.Join(", ", message.To.Select(t => t.Address))}: {message.Subject}";
            try
            {
                await smtp.SendMailAsync(message);
            }
            catch (Exception ex)
            {
                if (Activity != null) await Activity.WriteAsync("Email", "email", false, $"{detail} - {ex.Message}");
                throw;
            }

            if (Activity != null) await Activity.WriteAsync("Email", "email", true, detail);
        }
    }
}
