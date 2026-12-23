using System.Collections.ObjectModel;
using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;

namespace rschat;

/// Main window: QR login, conversation list and the open conversation. All state comes from the
/// host over HostClient; nothing here talks to Zalo directly.
public sealed partial class Win : Window
{
    readonly ObservableCollection<ThreadItem> threads = new();
    readonly Dictionary<string, ThreadItem> byid = new();
    HostClient? host;
    ThreadItem? cur;
    DispatcherQueueTimer? statustimer;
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
        olderbtn.Content = Str.Older;
        viewersave.Content = Str.Save;
        viewerclose.Content = Str.Close;
        searchbox.PlaceholderText = Str.SearchHint;
        syncbtn.Content = Str.SyncButton;
        syncheader.Text = Str.SyncHeader;
        closesyncbtn.Content = Str.Close;
        phonetitle.Text = Str.PhoneTitle;
        phonebtn.Content = Str.PhoneStart;
        resendbtn.Content = Str.PhoneResend;
        stopbtn.Content = Str.Stop;
        groupstitle.Text = Str.GroupsTitle;
        groupsbtn.Content = Str.GroupsStart;
        stopgroupsbtn.Content = Str.Stop;

        // Status text is global but history status comes from many conversations at once, so it
        // expires on its own instead of staying on screen long after the work it described.
        statustimer = DispatcherQueue.CreateTimer();
        statustimer.Interval = TimeSpan.FromSeconds(10);
        statustimer.IsRepeating = false;
        statustimer.Tick += (_, _) => statusline.Text = "";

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
        SetStatus("");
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
                SetStatus(s.Message);
                break;

            case MessageSentMsg s:
                if (cur != null && cur.Id == s.ThreadId && cur.AddSent(s))
                    ScrollBottom();
                break;

            case FileSavedMsg fs:
                Saved(fs);
                break;

            case FileFailedMsg ff:
                SetStatus("");
                Warn(Str.SaveFailed + ff.Error, InfoBarSeverity.Error);
                break;

            case HistoryFailedMsg f:
                EndLoading(f.ThreadId);
                Warn(Str.HistoryFailed, InfoBarSeverity.Warning);
                break;

            case HistoryDoneMsg d:
                EndLoading(d.ThreadId);
                if (d.ReachedStart && cur != null && cur.Id == d.ThreadId)
                    SetStatus(Str.ReachedStart);
                else if (statusline.Text.StartsWith("⏳"))
                    SetStatus("");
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
                Warn(e.Code switch
                {
                    "phone_sync_running" => Str.PhoneRunning,
                    "sync_running" => Str.GroupsRunning,
                    "no_media" => Str.NoMedia,
                    _ => Str.HostError + e.Code,
                }, InfoBarSeverity.Error);
                break;

            case SyncProgressMsg p:
                syncbar.IsIndeterminate = false;
                syncbar.Value = p.Percent;
                syncstatus.Text = p.Status;
                SetStatus(p.Status);
                break;

            case SyncDoneMsg d:
                syncbar.IsIndeterminate = false;
                syncbar.Value = d.Error == null && !d.Cancelled ? 100 : 0;
                syncstatus.Text = d.Cancelled ? Str.SyncCancelled
                    : d.Error != null ? Str.SyncFailed + d.Error
                    : string.Format(Str.SyncOk, d.Added);
                SetStatus(syncstatus.Text);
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
                if (it == cur)
                    it.ClearBadge(); // being read as it arrives
            }

            // Snapshots can be partial, so we only ever add or update; newest activity goes first.
            // OrderByDescending is stable, which keeps threads without a timestamp where they were.
            var want = threads.OrderByDescending(x => x.Pinned).ThenByDescending(x => x.Stamp).ToList();
            for (var i = 0; i < want.Count; i++)
            {
                var at = threads.IndexOf(want[i]);
                if (at != i)
                    threads.Move(at, i);
            }

            // Rebuilds the filtered view when a search is active, then puts the selection back
            // (moving items can drop it) without reacting to it.
            ApplyFilter();

            if (cur != null)
                chattitle.Text = cur.Name;
            if (curchanged && !ScrollToAnchor())
                ScrollBottom();
            RefreshLoading();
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
        anchor = null;
        ScrollBottom();
        input.Focus(FocusState.Programmatic);

        // Stored messages and anything newer are only fetched when a conversation is opened;
        // the host answers with `threads` events that fill msglist, then `history_done`.
        cur.ClearBadge();
        cur.Loading = true;
        RefreshLoading();
        _ = Fetch(cur, new Cmd.OpenThread(cur.Id, cur.IsGroup));
    }

    // ---- photos and files ----------------------------------------------------------------

    MessageItem? viewing;

    void photo_tapped(object sender, TappedRoutedEventArgs e)
    {
        e.Handled = true;
        OpenViewer((sender as FrameworkElement)?.DataContext as MessageItem);
    }

    void OpenViewer(MessageItem? m)
    {
        if (m?.FullUrl == null || !Uri.TryCreate(m.FullUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return;

        viewing = m;
        viewerhint.Text = "";
        viewerring.IsActive = true;
        var bmp = new BitmapImage();
        bmp.ImageOpened += (_, _) => viewerring.IsActive = false;
        bmp.ImageFailed += (_, _) =>
        {
            viewerring.IsActive = false;
            viewerhint.Text = Str.ImageFailed;
        };
        bmp.UriSource = uri;
        viewerimg.Source = bmp;
        viewer.Visibility = Visibility.Visible;
    }

    void CloseViewer()
    {
        viewing = null;
        viewer.Visibility = Visibility.Collapsed;
        viewerimg.Source = null;
        viewerring.IsActive = false;
    }

    void viewerbg_tapped(object sender, TappedRoutedEventArgs e) => CloseViewer();

    // The image itself must not close the viewer.
    void viewerimg_tapped(object sender, TappedRoutedEventArgs e) => e.Handled = true;

    void viewerclose_click(object sender, RoutedEventArgs e) => CloseViewer();

    void viewersave_click(object sender, RoutedEventArgs e) => Save(viewing);

    void savemedia_click(object sender, RoutedEventArgs e) => Save((sender as FrameworkElement)?.DataContext as MessageItem);

    /// Files go through the download command, photos and videos through the media one. Only
    /// the message ids travel: the host looks the address up in its own copy of the message.
    void Save(MessageItem? m)
    {
        if (m == null)
            return;
        SetStatus(Str.Downloading);
        _ = Send(m.MediaKind == "file" ? new Cmd.DownloadFile(m.ThreadId, m.Id) : new Cmd.SaveMedia(m.ThreadId, m.Id));
    }

    void Saved(FileSavedMsg f)
    {
        var reveal = new Button { Content = Str.Reveal };
        reveal.Click += (_, _) => Reveal(f.Path);
        bar.ActionButton = reveal;
        bar.Severity = InfoBarSeverity.Success;
        bar.Message = Str.Saved + f.FileName;
        bar.IsOpen = true;
        SetStatus("");
    }

    /// Selects the saved file in Explorer. It is never launched: a chat attachment may be anything.
    static void Reveal(string path)
    {
        try
        {
            var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
            psi.Arguments = File.Exists(path) ? $"/select,\"{path}\"" : $"\"{Path.GetDirectoryName(path)}\"";
            Process.Start(psi);
        }
        catch (Exception)
        {
            // Explorer failing to open is not worth interrupting the user for.
        }
    }

    // ---- search and copy -----------------------------------------------------------------

    void search_changed(object sender, TextChangedEventArgs e) => ApplyFilter();

    /// Shows all conversations, or only those whose name matches the search box (ignoring case
    /// and diacritics), and keeps the open conversation selected when it is still listed.
    void ApplyFilter()
    {
        var was = syncing;
        syncing = true;
        try
        {
            var q = TextUtil.Fold(searchbox.Text.Trim());
            if (q.Length == 0)
            {
                if (!ReferenceEquals(threadlist.ItemsSource, threads))
                    threadlist.ItemsSource = threads;
            }
            else
            {
                threadlist.ItemsSource = new ObservableCollection<ThreadItem>(
                    threads.Where(t => TextUtil.Fold(t.Name).Contains(q)));
            }

            if (cur != null && threadlist.Items.Contains(cur) && threadlist.SelectedItem != cur)
                threadlist.SelectedItem = cur;
        }
        finally
        {
            syncing = was;
        }
    }

    void copy_click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string text })
            return;
        var pack = new DataPackage();
        pack.SetText(text);
        Clipboard.SetContent(pack);
    }

    // ---- bulk sync -----------------------------------------------------------------------

    void sync_click(object sender, RoutedEventArgs e) =>
        syncpanel.Visibility = syncpanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

    void closesync_click(object sender, RoutedEventArgs e) => syncpanel.Visibility = Visibility.Collapsed;

    void phone_click(object sender, RoutedEventArgs e) => StartSync(new Cmd.SyncPhone(), Str.PhoneAsking);

    void resend_click(object sender, RoutedEventArgs e) => StartSync(new Cmd.ResendPhoneSync(), Str.PhoneAsking);

    void groups_click(object sender, RoutedEventArgs e) => StartSync(new Cmd.SyncGroups(), Str.GroupsStarted);

    void stop_click(object sender, RoutedEventArgs e)
    {
        syncstatus.Text = Str.Stopping;
        _ = Send(new Cmd.CancelPhoneSync());
    }

    void stopgroups_click(object sender, RoutedEventArgs e)
    {
        syncstatus.Text = Str.Stopping;
        _ = Send(new Cmd.CancelGroupSync());
    }

    void StartSync(object cmd, string text)
    {
        syncbar.Value = 0;
        syncbar.IsIndeterminate = true;
        syncstatus.Text = text;
        _ = Send(cmd);
    }

    void older_click(object sender, RoutedEventArgs e)
    {
        if (cur == null || cur.Loading)
            return;
        anchor = cur.Messages.Count > 0 ? cur.Messages[0].Id : null;
        cur.Loading = true;
        RefreshLoading();
        _ = Fetch(cur, new Cmd.LoadOlder(cur.Id, cur.IsGroup));
    }

    /// Sends a history request; when the host cannot take it, the spinner must not stay on.
    async Task Fetch(ThreadItem t, object cmd)
    {
        if (await Send(cmd))
            return;
        t.Loading = false;
        if (t == cur)
            RefreshLoading();
    }

    void EndLoading(string threadId)
    {
        if (!byid.TryGetValue(threadId, out var t))
            return;
        if (t == cur)
            anchor = null;
        t.Loading = false;
        if (t == cur)
            RefreshLoading();
    }

    /// Spinner, "load more" button and the empty-conversation hint all follow cur.Loading.
    void RefreshLoading()
    {
        var loading = cur is { Loading: true };
        loadring.IsActive = loading;
        loadring.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
        olderbtn.IsEnabled = cur != null && !loading;

        var empty = cur is { Loading: false } && cur.Messages.Count == 0;
        emptyhint.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        if (empty && cur != null)
            emptyhint.Text = cur.IsGroup ? Str.EmptyGroup : Str.EmptyDirect;
    }

    void SetStatus(string text)
    {
        statusline.Text = text;
        statustimer?.Stop();
        if (text.Length > 0)
            statustimer?.Start();
    }

    // Oldest message on screen when "load more" was clicked; kept in view while older ones arrive.
    string? anchor;

    bool ScrollToAnchor()
    {
        var item = anchor == null ? null : cur?.Messages.FirstOrDefault(m => m.Id == anchor);
        if (item == null)
            return false;
        msglist.UpdateLayout();
        msglist.ScrollIntoView(item, ScrollIntoViewAlignment.Leading);
        return true;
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
        // Qualified on purpose: importing Windows.System makes DispatcherQueue* names ambiguous.
        if (e.Key != Windows.System.VirtualKey.Enter)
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
        syncbtn.Visibility = Visibility.Collapsed;
        syncpanel.Visibility = Visibility.Collapsed;
        CloseViewer();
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
        syncbtn.Visibility = Visibility.Visible;
        ShowThread();
    }

    void Warn(string message, InfoBarSeverity severity)
    {
        bar.ActionButton = null; // an earlier "show in folder" button must not outlive its notice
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
