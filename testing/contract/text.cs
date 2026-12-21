using rschat;

/// Unit tests for the UI-free helpers in app/ui/textutil.cs.
static class TextTests
{
    public static int Run()
    {
        var fails = 0;
        void Check(bool ok, string what) { Console.WriteLine((ok ? "ok   " : "FAIL ") + what); if (!ok) fails++; }

        // search folding
        Check(TextUtil.Fold("Đỗ Tất Thành") == "do tat thanh", "Fold removes diacritics and maps đ");
        Check(TextUtil.Fold("ĐẶNG Văn").Contains("dang"), "Fold is case-insensitive");
        Check(TextUtil.Fold("Cloud của tôi").Contains("cua toi"), "Fold on a typical conversation name");

        // links
        string Show(string t) => string.Join("|", TextUtil.Split(t).Select(p => (p.IsLink ? "L:" : "T:") + p.Text));
        Check(Show("xem https://vt.tiktok.com/ZSsx2P15X/ nhé") == "T:xem |L:https://vt.tiktok.com/ZSsx2P15X/|T: nhé", "link in the middle");
        Check(Show("https://a.com/x, https://b.com") == "L:https://a.com/x|T:, |L:https://b.com", "comma after a link is not part of it");
        Check(Show("(https://a.com/x).") == "T:(|L:https://a.com/x|T:).", "closing bracket and full stop stay outside");
        Check(Show("không có link") == "T:không có link", "no link");
        Check(Show("") == "", "empty text");
        Check(Show("ftp://x.com và javascript:alert(1)") == "T:ftp://x.com và javascript:alert(1)", "only http(s) becomes a link");
        Check(Show("HTTPS://EXAMPLE.COM/A").StartsWith("L:"), "scheme is case-insensitive");

        // message days
        var ms = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var expect = DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime().Date;
        Check(TextUtil.LocalDay(ms) == expect, "milliseconds timestamp");
        Check(TextUtil.LocalDay(ms / 1000) == expect, "seconds timestamp gives the same day");
        Check(TextUtil.LocalDay(0) == null && TextUtil.LocalDay(-5) == null, "unknown timestamps give no day");
        Check(TextUtil.LocalDay(long.MaxValue) == null, "absurd timestamp does not throw");

        var today = new DateTime(2026, 12, 21);
        Check(TextUtil.DayLabel(today, today) == Str.Today, "today label");
        Check(TextUtil.DayLabel(today.AddDays(-1), today) == Str.Yesterday, "yesterday label");
        Check(TextUtil.DayLabel(new DateTime(2026, 3, 5), today) == "05/03/2026", "older day is dd/MM/yyyy");

        Console.WriteLine(fails == 0 ? "text: ok" : $"text: {fails} FAILED");
        return fails == 0 ? 0 : 1;
    }
}
