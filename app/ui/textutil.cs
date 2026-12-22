using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace rschat;

/// Text and date helpers with no WinUI types, so they are unit-tested on any OS (testing/contract).
public static class TextUtil
{
    /// Lower-case and without diacritics, so "dang" finds "Đặng" (đ does not decompose by itself).
    public static string Fold(string s)
    {
        var d = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var c in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                continue;
            sb.Append(c is 'đ' or 'Đ' ? 'd' : char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    public readonly record struct Piece(string Text, bool IsLink);

    static readonly Regex url = new(@"https?://[^\s<>""]+", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// Splits text into plain runs and http(s) links. Punctuation that merely ends a sentence
    /// ("see https://a.com/x, ok") stays outside the link.
    public static List<Piece> Split(string text)
    {
        var parts = new List<Piece>();
        var at = 0;
        foreach (Match m in url.Matches(text))
        {
            var link = m.Value.TrimEnd('.', ',', ')', ']', '}', '!', '?', ';', ':', '\'', '"');
            if (link.Length <= "https://".Length - 1 || !Uri.TryCreate(link, UriKind.Absolute, out _))
                continue;
            if (m.Index > at)
                parts.Add(new Piece(text[at..m.Index], false));
            parts.Add(new Piece(link, true));
            at = m.Index + link.Length;
        }
        if (at < text.Length)
            parts.Add(new Piece(text[at..], false));
        return parts;
    }

    /// Size to draw an image of `w` x `h` so it fits a `max` square without being enlarged;
    /// a default square when the size is unknown.
    public static (double W, double H) FitSize(int w, int h, double max = 320)
    {
        if (w <= 0 || h <= 0)
            return (240, 240);
        var scale = Math.Min(1.0, max / Math.Max(w, h));
        return (Math.Round(w * scale), Math.Round(h * scale));
    }

    /// Local calendar day of a message timestamp (seconds or milliseconds); null when unknown.
    public static DateTime? LocalDay(long ts)
    {
        if (ts <= 0 || ts > 4_000_000_000_000)
            return null;
        var at = ts < 100_000_000_000 ? DateTimeOffset.FromUnixTimeSeconds(ts) : DateTimeOffset.FromUnixTimeMilliseconds(ts);
        return at.ToLocalTime().Date;
    }

    public static string DayLabel(DateTime day, DateTime today) =>
        day == today ? Str.Today
        : day == today.AddDays(-1) ? Str.Yesterday
        : day.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
}
