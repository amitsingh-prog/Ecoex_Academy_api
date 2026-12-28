using Ecoex_Academy_Api.Model;
using System.Net;
using System.Text;

namespace Ecoex_Academy_Api.Services.Mailing
{
    /// <summary>The footer of every mail. The admin previews and the sent mail are both built here.</summary>
    public static class EmailFooterHtml
    {
        private static string Encode(string? text) => WebUtility.HtmlEncode(text ?? "");

        public static string Render(EmailFooter footer, string baseUrl, string? unsubscribeUrl)
        {
            var html = new StringBuilder();

            if (EmailImages.IsPath(footer.ImagePath))
            {
                var width = Math.Clamp(footer.ImageWidth, 40, 560);
                html.Append($"<img src=\"{Encode(baseUrl + footer.ImagePath)}\" alt=\"{Encode(footer.CompanyName)}\" width=\"{width}\" ")
                    .Append($"style=\"display:block;width:100%;max-width:{width}px;height:auto;border:0;margin:0 auto 20px\">");
            }

            var icons = new (string File, string Name, string? Url)[]
            {
                ("facebook", "Facebook", footer.FacebookUrl), ("instagram", "Instagram", footer.InstagramUrl),
                ("linkedin", "LinkedIn", footer.LinkedInUrl), ("youtube", "YouTube", footer.YouTubeUrl)
            }.Where(i => EmailBlocks.IsLink(i.Url)).ToList();
            if (icons.Count > 0)
            {
                html.Append("<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"margin:0 auto 24px\"><tr>");
                foreach (var icon in icons)
                    html.Append($"<td style=\"padding:0 6px\"><a href=\"{Encode(icon.Url)}\" target=\"_blank\" rel=\"noopener\">")
                        .Append($"<img src=\"{Encode(baseUrl)}/images/social/{icon.File}.png\" width=\"40\" height=\"40\" alt=\"{icon.Name}\" style=\"display:block;border:0;width:40px;height:40px\"></a></td>");
                html.Append("</tr></table>");
            }

            var map = EmailBlocks.IsLink(footer.AddressLink)
                ? footer.AddressLink!
                : "https://www.google.com/maps/search/?api=1&query=" + Uri.EscapeDataString(footer.Address);
            html.Append($"<div style=\"font-size:18px;line-height:1.4;font-weight:bold;color:#1f2933\">{Encode(footer.CompanyName)}</div>")
                .Append($"<div style=\"font-size:14px;line-height:1.6;font-weight:bold;margin-top:8px\"><a href=\"{Encode(map)}\" target=\"_blank\" style=\"color:#1155cc;text-decoration:underline\">{Encode(footer.Address)}</a></div>");

            if (!string.IsNullOrWhiteSpace(footer.Note))
                html.Append($"<div style=\"font-size:14px;line-height:1.6;color:#5f6b76;margin-top:20px\">{Encode(footer.Note)}</div>");
            if (unsubscribeUrl != null)
                html.Append($"<div style=\"font-size:13px;margin-top:8px\"><a href=\"{Encode(unsubscribeUrl)}\" target=\"_blank\" style=\"color:#5f6b76;text-decoration:underline\">Unsubscribe</a></div>");

            return EmailBlocks.Wrap(html.ToString(), "center", "32px 20px", "#e9eef2");
        }

        /// <summary>The footer goes last inside the body.</summary>
        public static string AddTo(string page, string footer)
        {
            var block = "<div style=\"padding-top:24px\">" + footer + "</div>";
            var end = page.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
            return end < 0 ? page + block : page.Insert(end, block);
        }
    }
}
