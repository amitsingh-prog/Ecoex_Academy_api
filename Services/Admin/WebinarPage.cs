using Ecoex_Academy_Api.Model;
using Ecoex_Academy_Api.Services.Mailing;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Ecoex_Academy_Api.Services.Admin
{
    /// <summary>
    /// What goes in a webinar mail. The admin page has already turned the uploaded page into a mail layout
    /// (wwwroot/admin/webinar-mail.js); here the webinar's details are filled in and the pictures taken out.
    /// </summary>
    public static class WebinarPage
    {
        private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.Singleline;

        private static readonly Regex Script = new(@"<script\b[^>]*>.*?</script\s*>", Options);
        private static readonly Regex Picture = new(@"(<img\b[^>]*?\bsrc\s*=\s*)([""'])data:(image/(?:png|jpe?g|gif|webp));base64,([^""']+)\2", Options);

        /// <summary>True when the page still needs scripts to show, which no mail app runs.</summary>
        public static bool HasScripts(string html) => Script.IsMatch(html);

        /// <summary>
        /// The mail body (uploaded page and blocks) with {WebinarDate}, {ZoomLink}, {MeetingId} and {Passcode} filled in.
        /// Whatever the page does not place itself is added in a card at the end.
        /// </summary>
        public static string Full(Webinar webinar, string baseUrl)
        {
            // The Zoom link, date, Meeting ID and passcode are all optional: only what is filled in goes into the mail.
            var link = WebUtility.HtmlEncode(webinar.ZoomLink);
            var dated = webinar.WebinarDate.Year >= 2000;
            var day = dated ? webinar.WebinarDate.ToString("dddd, d MMMM yyyy", CultureInfo.InvariantCulture) : "";
            var time = dated ? webinar.WebinarDate.ToString("h:mm tt", CultureInfo.InvariantCulture) + " IST" : "";
            var date = dated ? webinar.WebinarDate.ToString("dd MMM yyyy, hh:mm tt", CultureInfo.InvariantCulture) + " IST" : day;
            var meeting = WebUtility.HtmlEncode(webinar.MeetingId);
            var passcode = WebUtility.HtmlEncode(webinar.Passcode);
            var fields = new (string Tag, string Value)[]
            {
                ("{WebinarDate}", date), ("{ZoomLink}", link), ("{MeetingId}", meeting), ("{Passcode}", passcode)
            };

            var html = EmailBlocks.Compose(webinar.BodyHtml.TrimStart('\uFEFF'), webinar.BodyBlocks, baseUrl);
            var missing = new HashSet<string>();
            foreach (var field in fields)
            {
                if (html.Contains(field.Tag, StringComparison.OrdinalIgnoreCase))
                    html = html.Replace(field.Tag, field.Value, StringComparison.OrdinalIgnoreCase);
                else
                    missing.Add(field.Tag);
            }
            // An empty value has nothing to add to the card.
            missing.RemoveWhere(tag => fields.First(f => f.Tag == tag).Value.Length == 0);
            if (missing.Count == 0) return html;

            // A link on its own is just the button, without the heading.
            var card = new StringBuilder(missing.Count == 1 && missing.Contains("{ZoomLink}") ? ""
                : "<div style=\"font-size:13px;line-height:1.4;font-weight:bold;letter-spacing:2px;text-transform:uppercase;color:#2e8634;margin:0 0 12px\">Webinar details</div>");
            if (missing.Contains("{WebinarDate}"))
            {
                card.Append($"<div style=\"font-size:22px;line-height:1.4;font-weight:bold;color:#1f2a24\">{day}</div>");
                if (time.Length > 0) card.Append($"<div style=\"font-size:16px;line-height:1.6;color:#5f6b66\">{time}</div>");
            }
            if (missing.Contains("{ZoomLink}"))
                card.Append("<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"margin:20px auto 0\"><tr>")
                    .Append("<td bgcolor=\"#2e8634\" style=\"border-radius:30px;background-color:#2e8634;mso-padding-alt:13px 32px\">")
                    .Append($"<a href=\"{link}\" target=\"_blank\" style=\"display:inline-block;padding:13px 32px;font-size:16px;font-weight:bold;color:#ffffff;text-decoration:none\">Join Zoom Meeting</a>")
                    .Append("</td></tr></table>");

            // Mail apps turn a bare meeting number into a phone link; inside a link of our own it stays plain.
            var number = link.Length > 0 ? $"<a href=\"{link}\" target=\"_blank\" style=\"color:#1f2a24;text-decoration:none\">{meeting}</a>" : meeting;
            var boxes = new[] { (Tag: "{MeetingId}", Label: "Meeting ID", Value: number), (Tag: "{Passcode}", Label: "Passcode", Value: passcode) }
                .Where(b => missing.Contains(b.Tag)).ToList();
            if (boxes.Count > 0)
            {
                card.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"max-width:420px;margin:22px auto 0;background-color:#ffffff;border:1px solid #dcecd3;border-radius:10px;border-collapse:separate\"><tr>");
                for (var i = 0; i < boxes.Count; i++)
                    card.Append($"<td align=\"center\" width=\"{100 / boxes.Count}%\" style=\"padding:14px 8px;text-align:center;{(i > 0 ? "border-left:1px solid #dcecd3;" : "")}\">")
                        .Append($"<div style=\"font-size:11px;line-height:1.6;letter-spacing:1px;text-transform:uppercase;color:#5f6b66\">{boxes[i].Label}</div>")
                        .Append($"<div style=\"font-size:18px;line-height:1.5;font-weight:bold;color:#1f2a24;word-break:break-word\">{boxes[i].Value}</div></td>");
                card.Append("</tr></table>");
            }

            var box = "<div style=\"padding-top:24px\">" + EmailBlocks.Wrap(card.ToString(), "center", "32px 20px", "#f1f8e9") + "</div>";
            var end = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
            return end < 0 ? html + box : html.Insert(end, box);
        }

        /// <summary>The body of the mail. Pictures are still written inside the page; see <see cref="TakeOutPictures"/>.</summary>
        public static string ForMail(Webinar webinar, string baseUrl) => Script.Replace(Full(webinar, baseUrl), "");

        /// <summary>
        /// Mail apps do not show pictures written inside the page, so each is sent as part of the mail and
        /// referred to as "cid:...".
        /// </summary>
        public static (string Html, List<(string Id, string Type, byte[] Bytes)> Pictures) TakeOutPictures(string html)
        {
            var pictures = new List<(string Id, string Type, byte[] Bytes)>();
            html = Picture.Replace(html, m =>
            {
                try
                {
                    var bytes = Convert.FromBase64String(m.Groups[4].Value);
                    var id = $"picture{pictures.Count + 1}";
                    pictures.Add((id, m.Groups[3].Value.ToLowerInvariant(), bytes));
                    return $"{m.Groups[1].Value}{m.Groups[2].Value}cid:{id}{m.Groups[2].Value}";
                }
                catch (FormatException)
                {
                    return m.Value;
                }
            });
            return (html, pictures);
        }
    }
}
