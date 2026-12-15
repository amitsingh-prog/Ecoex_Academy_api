using System.Text.Json;
using System.Text.RegularExpressions;
using Ecoeex_Academy_Api.DTO;
using Ganss.Xss;

namespace Ecoeex_Academy_Api.Services
{
    // Validation, HTML cleaning and JSON storage for the Knowledge module.
    public static partial class KnowledgeContent
    {
        public const string UploadPath = "/uploads/knowledge/";

        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
        private static readonly HtmlSanitizer Sanitizer = CreateSanitizer();

        private static readonly string[] BlockTypes =
            { "text", "cards", "callout", "tabs", "chain", "table", "image", "diagram", "calculator" };

        private static HtmlSanitizer CreateSanitizer()
        {
            var sanitizer = new HtmlSanitizer();
            sanitizer.AllowedTags.Clear();
            foreach (var tag in new[] { "p", "br", "div", "span", "b", "strong", "i", "em", "u", "ul", "ol", "li", "h3", "h4", "a" })
                sanitizer.AllowedTags.Add(tag);
            sanitizer.AllowedAttributes.Clear();
            sanitizer.AllowedAttributes.Add("href");
            sanitizer.AllowedCssProperties.Clear();
            sanitizer.AllowedSchemes.Clear();
            sanitizer.AllowedSchemes.Add("http");
            sanitizer.AllowedSchemes.Add("https");
            sanitizer.AllowedSchemes.Add("mailto");
            return sanitizer;
        }

        public static string Clean(string? html)
        {
            if (string.IsNullOrWhiteSpace(html)) return "";
            lock (Sanitizer) return Sanitizer.Sanitize(html);
        }

        public static string? Text(string? value)
        {
            var trimmed = value?.Trim();
            return string.IsNullOrEmpty(trimmed) ? null : trimmed;
        }

        public static string Slugify(string? value)
        {
            var slug = NotSlugCharacters().Replace((value ?? "").ToLowerInvariant(), "-").Trim('-');
            return slug.Length > 200 ? slug[..200].Trim('-') : slug;
        }

        // Only images uploaded through this API may be stored.
        public static bool IsUploadedImage(string? url) =>
            string.IsNullOrEmpty(url) || UploadedImage().IsMatch(url);

        public static string? TooLong(params (string Name, string? Value, int Max)[] fields)
        {
            foreach (var (name, value, max) in fields)
                if (value != null && value.Length > max)
                    return $"{name} can be at most {max} characters.";
            return null;
        }

        // Cleans the blocks in place and returns an error message, or null when they are valid.
        public static string? PrepareBlocks(List<KnowledgeBlock> blocks)
        {
            if (blocks.Count > 40) return "A section can have at most 40 blocks.";

            foreach (var block in blocks)
            {
                if (block == null || !BlockTypes.Contains(block.Type)) return "Unknown block type.";
                if (!IsUploadedImage(block.Src)) return "Upload the block image first.";
                if (block.Items?.Count > 20) return "A block can have at most 20 items.";
                if (block.Type is "cards" or "tabs" or "chain" && (block.Items == null || block.Items.Count == 0))
                    return "Add at least one item to the block.";
                if (block.Html?.Length > 30000) return "Block text is too long.";

                block.Html = block.Html == null ? null : Clean(block.Html);

                var error = TooLong(
                    ("Heading", block.Heading, 200),
                    ("Column name", block.Col1, 100), ("Column name", block.Col2, 100),
                    ("Row name", block.Row1, 100), ("Row name", block.Row2, 100),
                    ("Box title", block.T1, 200), ("Box text", block.X1, 1000),
                    ("Box title", block.T2, 200), ("Box text", block.X2, 1000),
                    ("Box title", block.T3, 200), ("Box text", block.X3, 1000),
                    ("Box title", block.T4, 200), ("Box text", block.X4, 1000),
                    ("Card title", block.ATitle, 200), ("Card text", block.AText, 1000), ("Card note", block.ANote, 200),
                    ("Card title", block.FTitle, 200), ("Card text", block.FText, 1000), ("Card note", block.FNote, 200),
                    ("Left box", block.LeftBox, 40),
                    ("Centre circle", block.Centre, 24),
                    ("Right box", block.RightBox, 40),
                    ("Left arrow word", block.LeftArrow, 12),
                    ("Left arrow small text", block.LeftNote, 16),
                    ("Right arrow word", block.RightArrow, 12),
                    ("Right arrow small text", block.RightNote, 16),
                    ("Both ticked", block.BothTitle, 200),
                    ("Both ticked", block.BothText, 500),
                    ("Only left ticked", block.ImpactTitle, 200),
                    ("Only left ticked", block.ImpactText, 500),
                    ("Only right ticked", block.FinancialTitle, 200),
                    ("Only right ticked", block.FinancialText, 500),
                    ("Nothing ticked", block.NoneTitle, 200),
                    ("Nothing ticked", block.NoneText, 500));
                if (error != null) return error;

                foreach (var item in block.Items ?? new())
                {
                    if (item == null) return "A block item is empty.";
                    error = TooLong(
                        ("Item title", item.Title, 200), ("Item text", item.Text, 2000),
                        ("Tab name", item.Name, 80), ("Points", item.Points, 2000),
                        ("Label", item.Tag, 200), ("Type", item.Kind, 40),
                        ("Time horizon", item.Horizon, 80), ("Steps", item.Steps, 1000));
                    if (error != null) return error;
                }
            }

            return null;
        }

        public static string? CheckPage(KnowledgePage page)
        {
            var head = page.Head ?? new KnowledgePageHeader();
            var foot = page.Foot ?? new KnowledgePageFooter();

            if (!IsUploadedImage(head.LogoUrl)) return "Upload the page logo first.";
            if (head.Stats?.Count > 8) return "A page can have at most 8 number boxes.";
            if (head.Stats?.Any(s => s == null || s.Num?.Length > 12 || s.Text?.Length > 100) == true)
                return "A number box is too long.";

            return TooLong(
                ("Top label", head.Eyebrow, 200), ("Big title", head.Title, 200),
                ("Subtitle", head.Subtitle, 300), ("Introduction", head.Intro, 1000),
                ("Footer label", foot.Eyebrow, 200), ("Footer heading", foot.Title, 200),
                ("Footer text", foot.Text, 1000), ("Question line", foot.Ask, 200),
                ("Button text", foot.Button, 100), ("Last line", foot.Note, 200));
        }

        public static string Write<T>(T value) => JsonSerializer.Serialize(value, Json);

        public static List<KnowledgeBlock> ReadBlocks(string? json) =>
            string.IsNullOrWhiteSpace(json)
                ? new()
                : JsonSerializer.Deserialize<List<KnowledgeBlock>>(json, Json) ?? new();

        public static KnowledgePage ReadPage(string? json)
        {
            var page = string.IsNullOrWhiteSpace(json)
                ? new KnowledgePage()
                : JsonSerializer.Deserialize<KnowledgePage>(json, Json) ?? new KnowledgePage();
            page.Head ??= new KnowledgePageHeader();
            page.Foot ??= new KnowledgePageFooter();
            page.Head.Stats ??= new();
            return page;
        }

        [GeneratedRegex("[^a-z0-9]+")]
        private static partial Regex NotSlugCharacters();

        [GeneratedRegex(@"^/uploads/knowledge/[a-zA-Z0-9_-]+\.(jpg|png|webp)$")]
        private static partial Regex UploadedImage();
    }
}
