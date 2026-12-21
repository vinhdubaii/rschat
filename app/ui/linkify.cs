using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;

namespace rschat;

/// Attached property that fills a TextBlock from plain text, turning http(s) URLs into links.
/// Used in the message templates: local:Linkify.Text="{x:Bind Text}".
public static class Linkify
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(Linkify), new PropertyMetadata("", OnText));

    public static string GetText(DependencyObject d) => (string)d.GetValue(TextProperty);

    public static void SetText(DependencyObject d, string value) => d.SetValue(TextProperty, value);

    static void OnText(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock tb)
            return;

        tb.Inlines.Clear();
        foreach (var piece in TextUtil.Split(e.NewValue as string ?? ""))
        {
            if (!piece.IsLink)
            {
                tb.Inlines.Add(new Run { Text = piece.Text });
                continue;
            }
            // Split() only yields absolute URLs; the scheme check keeps anything but http(s) out.
            if (!Uri.TryCreate(piece.Text, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                tb.Inlines.Add(new Run { Text = piece.Text });
                continue;
            }
            // Same colour as the surrounding text, so a link stays readable on both bubble colours.
            var link = new Hyperlink { NavigateUri = uri, Foreground = tb.Foreground };
            link.Inlines.Add(new Run { Text = piece.Text });
            tb.Inlines.Add(link);
        }
    }
}
