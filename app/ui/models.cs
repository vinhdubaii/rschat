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
}

/// One chat message. Immutable: a changed message arrives as a new item.
public sealed class MessageItem
{
    public MessageItem(MessageDto d)
    {
        Id = d.Id;
        ClientId = d.ClientMessageId;
        // Media and other non-text messages arrive without text; never show an empty bubble.
        Text = d.Text.Length > 0 ? d.Text : Str.NoText;
        Time = d.Time;
        Ts = d.Ts;
        Out = d.IsOutgoing;
    }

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

    /// Applies a snapshot from the host. Returns true when the visible messages changed.
    public bool Update(ThreadDto d)
    {
        Name = d.Name;
        Preview = d.Preview;
        Time = d.Time;
        IsGroup = d.IsGroup;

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
        foreach (var m in d.Messages)
            Messages.Add(new MessageItem(m));
        return true;
    }

    /// Adds a message the host reported as sent, unless we already have it.
    public bool AddSent(MessageSentMsg m)
    {
        foreach (var x in Messages)
            if (x.Id == m.MsgId || (m.ClientMessageId.Length > 0 && x.ClientId == m.ClientMessageId))
                return false;
        var ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Messages.Add(new MessageItem(new MessageDto(m.MsgId, "", m.Text, DateTime.Now.ToString("HH:mm"), ts, true, m.ClientMessageId)));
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
