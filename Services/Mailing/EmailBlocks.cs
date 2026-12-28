using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ecoex_Academy_Api.Services.Mailing
{
    /// <summary>One part of a mail body: the uploaded HTML page, a picture or a call to action.</summary>
    public sealed class EmailBlock
    {
        /// <summary>"page", "image" or "button".</summary>
        public string Type { get; set; } = "";

        public string? Image { get; set; }
        public string? Alt { get; set; }
        public string? Link { get; set; }
        public int Width { get; set; } = 560;

        /// <summary>A small line above the heading.</summary>
        public string? Label { get; set; }
        public string? Heading { get; set; }
        public string? Text { get; set; }
        /// <summary>A bold line just above the button.</summary>
        public string? Ask { get; set; }
        public string? ButtonText { get; set; }
        public string? Url { get; set; }
        public string? ButtonColor { get; set; }
        public string? TextColor { get; set; }
        /// <summary>A small line under the button.</summary>
        public string? Closing { get; set; }
        public string? Background { get; set; }

        public string? Align { get; set; }
    }

    /// <summary>
    /// The blocks of a mail as table-based HTML with the styles on each element, at most 600 pixels wide.
    /// The admin preview and the sent mail are both built here.
    /// </summary>
    public static partial class EmailBlocks
    {
        public const int Max = 20;
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        [GeneratedRegex(@"^#[0-9a-fA-F]{6}$")]
        private static partial Regex Colour();

        [GeneratedRegex(@"<body\b[^>]*>", RegexOptions.IgnoreCase)]
        private static partial Regex BodyTag();

        public static List<EmailBlock>? Read(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                return JsonSerializer.Deserialize<List<EmailBlock>>(json, Json)?.Where(b => b != null).ToList();
            }
            catch (JsonException)
            {
                return null;
            }
        }

        public static string Write(List<EmailBlock> blocks) => JsonSerializer.Serialize(blocks, Json);

        /// <summary>A web address, or {ZoomLink}, which is filled in when the mail is built.</summary>
        public static bool IsLink(string? link) =>
            link == "{ZoomLink}" ||
            (link is { Length: <= 1000 } && !link.Any(c => char.IsWhiteSpace(c) || c is '"' or '<' or '>') &&
             Uri.TryCreate(link, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps));

        /// <summary>The reason the blocks cannot be saved, or null.</summary>
        public static string? Validate(List<EmailBlock> blocks, Func<string?, bool> imageExists)
        {
            if (blocks.Count > Max) return $"A mail can have up to {Max} blocks.";
            if (blocks.Count(b => b.Type == "page") > 1) return "A mail can have only one HTML page block.";

            for (var i = 0; i < blocks.Count; i++)
            {
                var b = blocks[i];
                var name = $"Block {i + 1}";
                if (b.Type == "page") continue;
                if (b.Type is not ("image" or "button")) return $"{name}: this kind of block is not known.";
                if (b.Align is not ("left" or "center" or "right")) return $"{name}: choose the alignment.";

                if (b.Type == "image")
                {
                    if (!imageExists(b.Image)) return $"{name} (image): upload an image.";
                    if (b.Alt is { Length: > 200 }) return $"{name} (image): the alt text can have up to 200 characters.";
                    if (!string.IsNullOrEmpty(b.Link) && !IsLink(b.Link)) return $"{name} (image): enter the full link, starting with https://";
                    if (b.Width is < 40 or > 600) return $"{name} (image): the width must be 40 to 600 pixels.";
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(b.Heading) || b.Heading.Length > 200) return $"{name} (button): enter a heading of up to 200 characters.";
                    if (b.Label is { Length: > 100 }) return $"{name} (button): the small top line can have up to 100 characters.";
                    if (b.Ask is { Length: > 200 }) return $"{name} (button): the line above the button can have up to 200 characters.";
                    if (b.Closing is { Length: > 200 }) return $"{name} (button): the closing line can have up to 200 characters.";
                    if (!string.IsNullOrEmpty(b.Background) && !Colour().IsMatch(b.Background)) return $"{name} (button): choose the background colour.";
                    if (b.Text is { Length: > 2000 }) return $"{name} (button): the paragraph can have up to 2000 characters.";
                    if (string.IsNullOrWhiteSpace(b.ButtonText) || b.ButtonText.Length > 60) return $"{name} (button): enter the button text (up to 60 characters).";
                    if (!IsLink(b.Url)) return $"{name} (button): enter the button link, starting with https:// (or {{ZoomLink}}).";
                    if (!Colour().IsMatch(b.ButtonColor ?? "") || !Colour().IsMatch(b.TextColor ?? "")) return $"{name} (button): choose the colours.";
                }
            }
            return null;
        }

        /// <summary>
        /// The uploaded page with the other blocks placed above and below it, in their order. A call to action
        /// built into the end of the page is left out.
        /// </summary>
        public static string Compose(string page, string? blocksJson, string baseUrl)
        {
            var blocks = Read(blocksJson);
            if (blocks == null) return PageCta.Remove(page);

            var at = blocks.FindIndex(b => b.Type == "page");
            var before = Render(blocks.Take(Math.Max(at, 0)), baseUrl);
            var after = Render(blocks.Skip(at + 1), baseUrl);
            if (at < 0) page = "";
            else page = PageCta.Remove(page);

            if (string.IsNullOrWhiteSpace(page))
                return "<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"></head>"
                    + $"<body style=\"margin:0;padding:0;background-color:#ffffff\">{before}{after}</body></html>";

            // Phones need this to show the mail at their own width.
            if (!page.Contains("name=\"viewport\"", StringComparison.OrdinalIgnoreCase))
            {
                const string viewport = "<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">";
                var head = page.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
                var body = BodyTag().Match(page);
                page = page.Insert(head >= 0 ? head : body.Success ? body.Index : 0, viewport);
            }

            var open = BodyTag().Match(page);
            if (before.Length > 0) page = open.Success ? page.Insert(open.Index + open.Length, before) : before + page;
            var close = page.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
            return close < 0 ? page + after : page.Insert(close, after);
        }

        private static string Render(IEnumerable<EmailBlock> blocks, string baseUrl)
        {
            var html = new StringBuilder();
            foreach (var block in blocks)
            {
                if (block.Type == "image") html.Append(Picture(block, baseUrl));
                else if (block.Type == "button") html.Append(Action(block));
            }
            return html.ToString();
        }

        private static string Encode(string? text) => WebUtility.HtmlEncode(text ?? "");

        /// <summary>A centred table of at most 600 pixels; Outlook is given the width separately.</summary>
        public static string Wrap(string inside, string align, string padding, string background = "#ffffff") =>
            "<!--[if mso]><table role=\"presentation\" width=\"600\" align=\"center\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\"><tr><td><![endif]-->"
            + $"<table role=\"presentation\" width=\"100%\" align=\"center\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" bgcolor=\"{background}\" style=\"width:100%;max-width:600px;margin:0 auto;background-color:{background}\">"
            + $"<tr><td align=\"{align}\" style=\"padding:{padding};text-align:{align};font-family:Arial,Helvetica,sans-serif\">{inside}</td></tr></table>"
            + "<!--[if mso]></td></tr></table><![endif]-->";

        private static string Align(EmailBlock block) => block.Align is "left" or "right" ? block.Align : "center";

        private static string Margin(string align) => align switch { "left" => "0 auto 0 0", "right" => "0 0 0 auto", _ => "0 auto" };

        private static string Picture(EmailBlock block, string baseUrl)
        {
            // In the preview a block may not have its picture yet.
            if (!EmailImages.IsPath(block.Image)) return "";
            var width = Math.Clamp(block.Width, 40, 600);
            var align = Align(block);
            var image = $"<img src=\"{Encode(baseUrl + block.Image)}\" alt=\"{Encode(block.Alt)}\" width=\"{width}\" "
                + $"style=\"display:block;width:100%;max-width:{width}px;height:auto;border:0;margin:{Margin(align)}\">";
            if (IsLink(block.Link)) image = $"<a href=\"{Encode(block.Link)}\" target=\"_blank\" style=\"text-decoration:none\">{image}</a>";
            return Wrap(image, align, "12px 0");
        }

        private static string Action(EmailBlock block)
        {
            var align = Align(block);
            var fill = Colour().IsMatch(block.ButtonColor ?? "") ? block.ButtonColor : "#4C9A2A";
            var ink = Colour().IsMatch(block.TextColor ?? "") ? block.TextColor : "#ffffff";

            var background = Colour().IsMatch(block.Background ?? "") ? block.Background! : "#ffffff";

            var html = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(block.Label))
                html.Append($"<div style=\"font-size:13px;line-height:1.4;font-weight:bold;letter-spacing:2px;text-transform:uppercase;color:{fill};margin:0 0 10px\">{Encode(block.Label)}</div>");
            if (!string.IsNullOrWhiteSpace(block.Heading))
                html.Append($"<div style=\"font-size:26px;line-height:1.3;font-weight:bold;color:#1f2a24;margin:0 0 14px\">{Encode(block.Heading)}</div>");
            if (!string.IsNullOrWhiteSpace(block.Text))
                html.Append($"<div style=\"font-size:16px;line-height:1.6;color:#5f6b66;margin:0 0 20px\">{Encode(block.Text).Replace("\r", "").Replace("\n", "<br>")}</div>");
            if (!string.IsNullOrWhiteSpace(block.Ask))
                html.Append($"<div style=\"font-size:16px;line-height:1.5;font-weight:bold;color:#1f2a24;margin:0 0 10px\">{Encode(block.Ask)}</div>");
            if (!string.IsNullOrWhiteSpace(block.ButtonText))
            {
                var link = IsLink(block.Url) ? Encode(block.Url) : "#";
                html.Append($"<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"margin:{Margin(align)}\"><tr>")
                    .Append($"<td bgcolor=\"{fill}\" style=\"border-radius:30px;background-color:{fill};mso-padding-alt:13px 28px\">")
                    .Append($"<a href=\"{link}\" target=\"_blank\" style=\"display:inline-block;padding:13px 28px;font-size:16px;font-weight:bold;color:{ink};text-decoration:none\">{Encode(block.ButtonText)}</a>")
                    .Append("</td></tr></table>");
            }
            if (!string.IsNullOrWhiteSpace(block.Closing))
                html.Append($"<div style=\"font-size:15px;line-height:1.6;color:#5f6b66;margin:22px 0 0\">{Encode(block.Closing)}</div>");
            return html.Length == 0 ? "" : Wrap(html.ToString(), align, "36px 20px", background);
        }
    }
}
