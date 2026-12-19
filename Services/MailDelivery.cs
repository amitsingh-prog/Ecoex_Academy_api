using System.Net.Mail;

namespace Ecoeex_Academy_Api.Services
{
    public static class MailDelivery
    {
        // When "Email:PickupDirectory" is set, mail is written there as .eml files and never sent.
        public static Task DeliverAsync(this SmtpClient smtp, MailMessage message, IConfiguration config)
        {
            var folder = config["Email:PickupDirectory"];
            if (!string.IsNullOrWhiteSpace(folder))
            {
                Directory.CreateDirectory(folder);
                smtp.EnableSsl = false;
                smtp.DeliveryMethod = SmtpDeliveryMethod.SpecifiedPickupDirectory;
                smtp.PickupDirectoryLocation = Path.GetFullPath(folder);
            }

            return smtp.SendMailAsync(message);
        }
    }
}
