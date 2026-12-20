using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;
using Windows.System;

namespace rschat;

/// Main window: QR login, conversation list and the open conversation. All state comes from the
/// host over HostClient; nothing here talks to Zalo directly.
public sealed partial class Win : Window
{
    readonly ObservableCollection<ThreadItem> threads = new();
    readonly Dictionary<string, ThreadItem> byid = new();
    HostClient? host;
    ThreadItem? cur;
    bool syncing;
    bool closing;

    public Win()
    {
        InitializeComponent();
        Title = Str.App;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(titlebar);

        threadlist.ItemsSource = threads;
        nothread.Text = Str.PickThread;
        input.PlaceholderText = Str.TypeHint;
        sendbtn.Content = Str.Send;
        retrybtn.Content = Str.Retry;

        Closed += on_closed;
        _ = Start();
    }

    // ---- host lifetime -------------------------------------------------------------------

    static string HostPath() => Path.Combine(AppContext.BaseDirectory, "rschat_host.exe");

    static string DataDir() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RSChat", "data");

    async Task Start()
    {
        ShowLogin(Str.Starting, Str.StartingHint, busy: true, retry: false, qr: false);

        var h = new HostClient();
        h.Msg += m => DispatcherQueue.TryEnqueue(() => OnMsg(m));
        h.Down += why => DispatcherQueue.TryEnqueue(() => OnDown(why));
        host = h;
        try
        {
            await h.StartAsync(HostPath(), DataDir());
        }
        catch (Exception e)
        {
            OnDown(e.Message);
        }
    }

    void OnDown(string why)
    {
        if (closing)
            return;
        var h = host;
        host = null;
        if (h != null)
            _ = h.DisposeAsync().AsTask();
        statusline.Text = "";
        ShowLogin(Str.DownTitle, why, busy: false, retry: true, qr: false);
    }

    void on_closed(object sender, WindowEventArgs e)
    {
        closing = true;
        var h = host;
        host = null;
        // Give the host a moment to stop cleanly (it flushes its stores); it is killed otherwise.
        if (h != null)
            Task.Run(() => h.DisposeAsync().AsTask()).Wait(TimeSpan.FromSeconds(4));
    }

    async Task<bool> Send(object cmd)
    {
        var h = host;
        if (h == null)
            return false;
        try
        {
            await h.SendAsync(cmd);
            return true;
        }
        catch (Exception e)
        {
            Warn(Str.HostError + e.Message, InfoBarSeverity.Error);
            return false;
        }
    }

    // ---- messages from the host ----------------------------------------------------------

    void OnMsg(HostMsg m)
    {
        if (closing)
            return;
        switch (m)
        {
            case ReadyMsg r:
                if (r.Protocol != HostClient.Protocol)
                {
                    OnDown(Str.Protocol);
                    break;
                }
                if (r.LoggedIn)
                    ShowChat();
                else
                    ShowLogin(Str.LoginTitle, Str.StartingHint, busy: true, retry: false, qr: false);
                break;

            case QrMsg q:
                _ = ShowQr(q.PngBase64);
                break;

            case QrScannedMsg s:
                ShowLogin(Str.ScannedTitle, string.Format(Str.ScannedHint, s.Name), busy: true, retry: false, qr: false);
                break;

            case QrFailedMsg f:
                ShowLogin(Str.LoginFailedTitle, f.Message, busy: false, retry: true, qr: false);
                break;

            case LoginSuccessMsg:
                ShowChat();
                break;

            case LoginFailedMsg f:
                ShowLogin(Str.LoginFailedTitle, f.Message, busy: false, retry: true, qr: false);
                break;

            case ThreadsMsg t:
                ShowChat();
                Sync(t);
                break;

            case StatusMsg s:
                statusline.Text = s.Message;
                break;

            case MessageSentMsg s:
                if (cur != null && cur.Id == s.ThreadId && cur.AddSent(s))
                    ScrollBottom();
                break;

            case HistoryFailedMsg:
                Warn(Str.HistoryFailed, InfoBarSeverity.Warning);
                break;

            case SendFailedMsg f:
                Warn(Str.SendFailed + f.Error, InfoBarSeverity.Error);
                break;

            case SessionExpiredMsg:
            case LoggedOutMsg:
                ShowLogin(Str.ExpiredTitle, Str.ExpiredHint, busy: true, retry: false, qr: false);
                _ = Send(new Cmd.RequestQr());
                break;

            case SessionUnreachableMsg:
                Warn(Str.Unreachable, InfoBarSeverity.Warning);
                break;

            case ErrorMsg e:
                Warn(Str.HostError + e.Code, InfoBarSeverity.Error);
                break;

            // PongMsg and UnmappedMsg need no UI.
        }
    }

    async Task ShowQr(string base64)
    {
        try
        {
            var bytes = Convert.FromBase64String(base64);
            using var ms = new InMemoryRandomAccessStream();
            using (var w = new DataWriter(ms))
            {
                w.WriteBytes(bytes);
                await w.StoreAsync();
                w.DetachStream();
            }
            ms.Seek(0);
            var bmp = new BitmapImage();
            await bmp.SetSourceAsync(ms);
            qrimage.Source = bmp;
            ShowLogin(Str.LoginTitle, Str.LoginHint, busy: false, retry: false, qr: true);
        }
        catch (Exception e)
        {
            ShowLogin(Str.LoginFailedTitle, e.Message, busy: false, retry: true, qr: false);
        }
    }

    // ---- conversation list ---------------------------------------------------------------

    void Sync(ThreadsMsg t)
    {
        syncing = true;
        try
        {
            var curchanged = false;
            foreach (var d in t.Threads)
            {
                if (!byid.TryGetValue(d.Id, out var it))
                {
                    it = new ThreadItem(d.Id);
                    byid[d.Id] = it;
                    threads.Add(it);
                }
                if (it.Update(d) && it == cur)
                    curchanged = true;
            }

            // Snapshots can be partial, so we only ever add or update; newest activity goes first.
            // OrderByDescending is stable, which keeps threads without a timestamp where they were.
            var want = threads.OrderByDescending(x => x.Stamp).ToList();
            for (var i = 0; i < want.Count; i++)
            {
                var at = threads.IndexOf(want[i]);
                if (at != i)
                    threads.Move(at, i);
            }

            // Moving items can drop the selection; put it back without reacting to it.
            if (cur != null && threadlist.SelectedItem != cur)
                threadlist.SelectedItem = cur;

            if (cur != null)
                chattitle.Text = cur.Name;
            if (curchanged)
                ScrollBottom();
        }
        finally
        {
            syncing = false;
        }
    }

    void thread_selected(object sender, SelectionChangedEventArgs e)
    {
        if (syncing)
            return;
        cur = threadlist.SelectedItem as ThreadItem;
        ShowThread();
    }

    void ShowThread()
    {
        var on = cur != null;
        nothread.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        threadview.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (cur == null)
            return;

        chattitle.Text = cur.Name;
        msglist.ItemsSource = cur.Messages;
        ScrollBottom();
        input.Focus(FocusState.Programmatic);

        // Stored messages and anything newer are only fetched when a conversation is opened;
        // the host answers with `threads` events that fill msglist.
        _ = Send(new Cmd.OpenThread(cur.Id, cur.IsGroup));
    }

    void ScrollBottom()
    {
        if (cur == null || cur.Messages.Count == 0)
            return;
        msglist.UpdateLayout();
        msglist.ScrollIntoView(cur.Messages[^1]);
    }

    // ---- sending -------------------------------------------------------------------------

    void send_click(object sender, RoutedEventArgs e) => _ = SendText();

    void input_key(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
            return;
        e.Handled = true;
        _ = SendText();
    }

    async Task SendText()
    {
        var text = input.Text.Trim();
        if (cur == null || text.Length == 0)
            return;

        input.Text = "";
        if (!await Send(new Cmd.SendMessage(cur.Id, text, cur.IsGroup)))
            input.Text = text; // keep what the user typed when the host could not take it
    }

    // ---- panes ---------------------------------------------------------------------------

    void ShowLogin(string title, string hint, bool busy, bool retry, bool qr)
    {
        loginpane.Visibility = Visibility.Visible;
        chatpane.Visibility = Visibility.Collapsed;
        logintitle.Text = title;
        loginhint.Text = hint;
        ring.IsActive = busy;
        ring.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        retrybtn.Visibility = retry ? Visibility.Visible : Visibility.Collapsed;
        qrimage.Visibility = qr ? Visibility.Visible : Visibility.Collapsed;
    }

    void ShowChat()
    {
        if (chatpane.Visibility == Visibility.Visible)
            return;
        loginpane.Visibility = Visibility.Collapsed;
        chatpane.Visibility = Visibility.Visible;
        ShowThread();
    }

    void Warn(string message, InfoBarSeverity severity)
    {
        bar.Severity = severity;
        bar.Message = message;
        bar.IsOpen = true;
    }

    void retry_click(object sender, RoutedEventArgs e)
    {
        // Host gone: start a fresh one. Otherwise the button only appears after a failed QR login.
        if (host == null)
            _ = Start();
        else
        {
            ShowLogin(Str.LoginTitle, Str.StartingHint, busy: true, retry: false, qr: false);
            _ = Send(new Cmd.RequestQr());
        }
    }
}
