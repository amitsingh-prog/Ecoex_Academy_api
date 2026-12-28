using System.ComponentModel.DataAnnotations;

namespace Ecoex_Academy_Api.Model
{
    /// <summary>The footer added to every mail. There is one row, with Id 1 (db/email_footer.sql).</summary>
    public class EmailFooter
    {
        [Key]
        public int Id { get; set; }
        /// <summary>A path under wwwroot, like /uploads/email/abc.png.</summary>
        public string? ImagePath { get; set; }
        public int ImageWidth { get; set; } = 160;
        public string? FacebookUrl { get; set; }
        public string? InstagramUrl { get; set; }
        public string? LinkedInUrl { get; set; }
        public string? YouTubeUrl { get; set; }
        public string CompanyName { get; set; } = "";
        public string Address { get; set; } = "";
        /// <summary>Left empty, the address opens Google Maps.</summary>
        public string? AddressLink { get; set; }
        public string? Note { get; set; }
        /// <summary>The API address the footer was saved through, for mails sent with no web request.</summary>
        public string? BaseUrl { get; set; }
        public string UpdatedBy { get; set; } = "";
        public DateTime UpdatedAt { get; set; }

        /// <summary>Used on every mail until a footer is saved in Settings.</summary>
        public static EmailFooter Default() => new()
        {
            Id = 1,
            ImagePath = "/images/ecoex-logo.png",
            ImageWidth = 200,
            FacebookUrl = "https://www.facebook.com/PlasticEPR",
            InstagramUrl = "https://www.instagram.com/ecoex.market/",
            LinkedInUrl = "https://www.linkedin.com/company/ecoex/",
            YouTubeUrl = "https://www.youtube.com/channel/UC8uTaWLKiraHbPnKh4bcubg",
            CompanyName = "Karma Ecotech Limited (EcoEx)",
            Address = "5C, 5th Floor, Hansalaya Building, Barakhamba Road, New Delhi - 110001",
            Note = "You've received it because you've subscribed to our newsletter."
        };
    }

    /// <summary>An address that asked for no more webinar mails.</summary>
    public class EmailUnsubscribe
    {
        [Key]
        public string Email { get; set; } = "";
        public DateTime UnsubscribedAt { get; set; }
        public string? IpAddress { get; set; }
    }
}
