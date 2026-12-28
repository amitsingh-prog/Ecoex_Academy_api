using System.Text.RegularExpressions;

namespace Ecoex_Academy_Api.Services.Mailing
{
    /// <summary>
    /// The call to action an uploaded page may end with: a short last section with a button in it. A mail shows
    /// only the calls to action added to it, so this one is left out.
    /// </summary>
    public static partial class PageCta
    {
        private const int MaxText = 600;

        // Comments and style sheets are matched first, so tags written inside them are not counted.
        [GeneratedRegex(@"<!--.*?-->|<(style|script)\b.*?</\1>|<(/?)(div|section|footer|aside)\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
        private static partial Regex Tags();

        [GeneratedRegex(@"<!--.*?-->|<(style|script)\b.*?</\1>|<[^>]*>|&nbsp;", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
        private static partial Regex Markup();

        [GeneratedRegex(@"\sstyle\s*=\s*""([^""]*)""", RegexOptions.IgnoreCase)]
        private static partial Regex Styles();

        private sealed class Section
        {
            public int Start;
            public int End;
            public Section? Last;
        }

        private static string Text(string html) => Markup().Replace(html, " ").Trim();

        // A button is something rounded that sits in the line, or a link with a colour behind it.
        private static bool HasButton(string html) => Styles().Matches(html).Select(m => m.Groups[1].Value.Replace(" ", "").ToLowerInvariant())
            .Any(s => s.Contains("border-radius") && (s.Contains("inline-block") || s.Contains("background")));

        /// <summary>Where that section is in the page, or null when the page does not end with one.</summary>
        public static (int Start, int Length)? Find(string page)
        {
            var open = new Stack<Section>();
            Section? last = null;
            foreach (Match tag in Tags().Matches(page))
            {
                if (tag.Groups[3].Length == 0) continue;
                if (tag.Groups[2].Length == 0) open.Push(new Section { Start = tag.Index });
                else if (open.TryPop(out var done))
                {
                    done.End = tag.Index + tag.Length;
                    if (open.TryPeek(out var parent)) parent.Last = done;
                    else last = done;
                }
            }

            // Nothing but closing tags may follow it. A long section is a wrapper: look at its own last part.
            if (last == null || Text(page[last.End..]).Length > 0) return null;
            for (var section = last; section != null; section = section.Last)
            {
                var html = page[section.Start..section.End];
                if (Text(html).Length > MaxText) continue;
                return HasButton(html) ? (section.Start, section.End - section.Start) : null;
            }
            return null;
        }

        public static string Remove(string page) =>
            Find(page) is { } found ? page.Remove(found.Start, found.Length) : page;
    }
}
