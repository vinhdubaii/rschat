using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace rschat;

public abstract class Obs : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }

    /// For properties computed from others.
    protected void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// One chat message. Immutable: a changed message arrives as a new item.
public sealed class MessageItem
{
    /// `prev` is the message right before this one in the list; it decides whether this one
    /// starts a new day (date header) or a new run from the same sender (name label).
    public MessageItem(MessageDto d, string threadId, bool group, MessageItem? prev)
    {
        Id = d.Id;
        ClientId = d.ClientMessageId;
        ThreadId = threadId;
        var media = d.Media;
        MediaKind = media?.Kind ?? "";
        FileName = media?.FileName ?? "";
        FullUrl = media?.Url;
        CanSave = media?.Url != null;
        // A message with media shows its caption (possibly none); any other message that arrives
        // without text must not be an empty bubble.
        Text = d.Text.Length > 0 ? d.Text : media != null ? "" : Str.NoText;
        if (media is { Kind: "photo" })
        {
            Thumb = Thumbnail(media.ThumbUrl ?? media.Url);
            (ThumbW, ThumbH) = TextUtil.FitSize(media.Width, media.Height);
        }
        Time = d.Time;
        Ts = d.Ts;
        Out = d.IsOutgoing;
        Sender = d.Sender;

        Day = TextUtil.LocalDay(d.Ts);
        var newday = Day != null && prev?.Day != Day;
        Header = newday ? TextUtil.DayLabel(Day!.Value, DateTime.Today) : "";
        ShowSender = group && !d.IsOutgoing && d.Sender.Length > 0
            && (newday || prev == null || prev.Out || prev.Sender != d.Sender);
    }

    public string ThreadId { get; }
    public string MediaKind { get; }
    public string FileName { get; }
    public string? FullUrl { get; }
    public bool CanSave { get; }
    public ImageSource? Thumb { get; }
    public double ThumbW { get; }
    public double ThumbH { get; }
    public Visibility PhotoVis => MediaKind == "photo" && Thumb != null ? Visibility.Visible : Visibility.Collapsed;
    public Visibility FileVis => MediaKind is "file" or "video" ? Visibility.Visible : Visibility.Collapsed;
    public Visibility TextVis => Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string FileIcon => MediaKind == "video" ? "\uE714" : "\uE8A5";
    public string FileLabel => MediaKind == "video" ? Str.Video : FileName;

    // Rebuilding a conversation recreates every item; sharing the decoded thumbnails keeps the
    // pictures from flickering and from being fetched again.
    static readonly Dictionary<string, ImageSource> thumbs = new();

    static ImageSource? Thumbnail(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return null;
        if (thumbs.TryGetValue(url!, out var known))
            return known;
        if (thumbs.Count > 400)
            thumbs.Clear();
        var img = new BitmapImage { DecodePixelWidth = 320, UriSource = uri };
        thumbs[url!] = img;
        return img;
    }

    public DateTime? Day { get; }
    public string Sender { get; }
    public string Header { get; }
    public bool ShowSender { get; }
    public Visibility HeaderVis => Header.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility SenderVis => ShowSender ? Visibility.Visible : Visibility.Collapsed;

    public string Id { get; }
    public string ClientId { get; }
    public string Text { get; }
    public string Time { get; }
    public long Ts { get; }
    public bool Out { get; }
}

public sealed class ThreadItem : Obs
{
    string name = "";
    string preview = "";
    string time = "";
    string? avatarurl;
    ImageSource? avatar;
    string? badge;
    bool pinned;
    bool muted;
    bool mention;

    public ThreadItem(string id)
    {
        Id = id;
    }

    public string Id { get; }
    public bool IsGroup { get; private set; }

    /// True from opening the conversation until the host reports its history load finished.
    public bool Loading { get; set; }
    public ObservableCollection<MessageItem> Messages { get; } = new();

    /// Timestamp of the newest known message; the list is ordered by it.
    public long Stamp { get; private set; }

    public string Name { get => name; private set => Set(ref name, value); }
    public string Preview { get => preview; private set => Set(ref preview, value); }
    public string Time { get => time; private set => Set(ref time, value); }
    public ImageSource? Avatar { get => avatar; private set => Set(ref avatar, value); }

    // Unread badge: null = none, "" = a plain dot (muted or marked unread), else the count.
    public string? Badge
    {
        get => badge;
        private set
        {
            if (Set(ref badge, value))
            {
                Raise(nameof(BadgeVis));
                Raise(nameof(BadgeText));
            }
        }
    }

    public bool Pinned
    {
        get => pinned;
        private set { if (Set(ref pinned, value)) Raise(nameof(PinVis)); }
    }

    public bool Muted
    {
        get => muted;
        private set
        {
            if (Set(ref muted, value))
            {
                Raise(nameof(MuteVis));
                Raise(nameof(BadgeOpacity));
            }
        }
    }

    public bool Mention
    {
        get => mention;
        private set { if (Set(ref mention, value)) Raise(nameof(BadgeText)); }
    }

    public Visibility BadgeVis => Badge != null ? Visibility.Visible : Visibility.Collapsed;
    public Visibility PinVis => Pinned ? Visibility.Visible : Visibility.Collapsed;
    public Visibility MuteVis => Muted ? Visibility.Visible : Visibility.Collapsed;
    public double BadgeOpacity => Muted ? 0.45 : 1.0;
    public string BadgeText => Badge == null ? "" : Mention && Badge.Length > 0 ? "@" + Badge : Badge;

    /// The conversation is open, so nothing in it is unread any more.
    public void ClearBadge() => Badge = null;

    /// Applies a snapshot from the host. Returns true when the visible messages changed.
    public bool Update(ThreadDto d)
    {
        Name = d.Name;
        Preview = d.Preview;
        Time = d.Time;
        IsGroup = d.IsGroup;
        Pinned = d.Pinned;
        Muted = d.Muted;
        Mention = d.Mention;
        Badge = d.Badge;

        if (d.Avatar != avatarurl)
        {
            avatarurl = d.Avatar;
            Avatar = MakeAvatar(d.Avatar);
        }

        // A list-only snapshot (no messages) must not wipe what we already show.
        if (d.Messages.Count == 0)
            return false;

        Stamp = d.Messages[^1].Ts;
        if (SameTail(d.Messages))
            return false;

        Messages.Clear();
        MessageItem? prev = null;
        foreach (var m in d.Messages)
        {
            var item = new MessageItem(m, Id, IsGroup, prev);
            Messages.Add(item);
            prev = item;
        }
        return true;
    }

    /// Adds a message the host reported as sent, unless we already have it.
    public bool AddSent(MessageSentMsg m)
    {
        foreach (var x in Messages)
            if (x.Id == m.MsgId || (m.ClientMessageId.Length > 0 && x.ClientId == m.ClientMessageId))
                return false;
        var ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var dto = new MessageDto(m.MsgId, "", m.Text, DateTime.Now.ToString("HH:mm"), ts, true, m.ClientMessageId, null);
        Messages.Add(new MessageItem(dto, Id, IsGroup, Messages.Count > 0 ? Messages[^1] : null));
        Stamp = Math.Max(Stamp, ts);
        Preview = m.Text;
        return true;
    }

    bool SameTail(List<MessageDto> d) =>
        Messages.Count == d.Count && Messages[^1].Id == d[^1].Id && Messages[^1].Text == d[^1].Text;

    // Only https image URLs are loaded: the host is trusted, but a URL is still just data.
    static ImageSource? MakeAvatar(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps)
            return null;
        return new BitmapImage(u);
    }
}

/// Picks the bubble template by direction; both templates live in win.xaml.
public sealed class MsgSelector : DataTemplateSelector
{
    public DataTemplate? Out { get; set; }
    public DataTemplate? In { get; set; }

    // Both templates are always set from XAML, hence the null-forgiving operators.
    protected override DataTemplate SelectTemplateCore(object item) =>
        (item is MessageItem { Out: true } ? Out : In)!;

    protected override DataTemplate SelectTemplateCore(object item, DependencyObject container) =>
        SelectTemplateCore(item);
}
