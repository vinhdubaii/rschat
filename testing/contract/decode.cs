using rschat;

static class Decode
{
    public static int Run(string dir)
    {
        var fails = 0;
        void Check(bool ok, string what) { if (!ok) { fails++; Console.WriteLine("FAIL: " + what); } }

        var lines = File.ReadAllLines(Path.Combine(dir, "host_msgs.ndjson"));
        var got = lines.Select(l => (l, m: HostClient.Decode(l))).ToList();
        foreach (var (l, m) in got) Check(m != null, "decode " + l[..Math.Min(60, l.Length)]);
        Console.WriteLine("decoded: " + string.Join(", ", got.Select(g => g.m?.GetType().Name)));

        var ready = got[0].m as ReadyMsg;
        Check(ready is { Protocol: 1, LoggedIn: true, Uin: "123", Name: "An", AppVersion: "0.1.9" }, "ready fields");
        Check(got[1].m is ReadyMsg { LoggedIn: false, Uin: null, Name: null }, "ready null fields");
        Check(got[2].m is PongMsg, "pong");
        Check(got[3].m is ErrorMsg { Code: "unauthorized" }, "error");
        Check(got[4].m is QrMsg { PngBase64: "iVBORw0KGgo=" }, "qr");
        Check(got[5].m is QrScannedMsg { Name: "An" }, "qr_scanned");
        Check(got[6].m is QrFailedMsg { Message: "hết hạn" }, "qr_failed");
        Check(got[7].m is LoginSuccessMsg { Uin: "123", Avatar: null }, "login_success");
        Check(got[8].m is LoginFailedMsg { Message: "sai" }, "login_failed");
        var th = got[9].m as ThreadsMsg;
        Check(th is { Source: "live", Account: "123", Epoch: 18446744073709551000UL }, "threads header");
        var t = th?.Threads[0];
        Check(t is { Id: "t1", Name: "Nhóm A", IsGroup: true, Avatar: "https://example.invalid/a.png", Badge: "3", Pinned: true, Muted: false, Mention: true }, "thread fields incl. badge/pinned/muted/mention");
        var msg = t?.Messages[0];
        Check(msg is { Id: "m1", IsOutgoing: true, Ts: 1766000000123, ClientMessageId: "c-9" }, "message fields");
        Check(msg?.Media is { Kind: "photo", ThumbUrl: "https://example.invalid/t.jpg", Url: "https://example.invalid/f.jpg", FileName: "", Width: 320, Height: 240 }, "message media");
        Check(msg?.Text == "xin chào \"bạn\"\nhai dòng", "message text with quotes + newline survived NDJSON");
        Check(got[10].m is StatusMsg { Message: "đang đồng bộ" }, "status");
        Check(got[11].m is MessageSentMsg { ThreadId: "t1", MsgId: "m2", ClientMessageId: "c-9", Text: "hi" }, "message_sent");
        Check(got[12].m is SendFailedMsg { ThreadId: "t1", Error: "mạng" }, "send_failed");
        Check(got[13].m is SessionExpiredMsg, "session_expired");
        Check(got[14].m is SessionUnreachableMsg, "session_unreachable");
        Check(got[15].m is LoggedOutMsg, "logged_out");
        Check(got[16].m is UnmappedMsg { Name: "CallStateChanged" }, "unmapped");
        Check(got[17].m is HistoryFailedMsg { ThreadId: "t1" }, "history_failed");
        Check(got[18].m is HistoryDoneMsg { ThreadId: "t1", Completed: true, ReachedStart: true }, "history_done");
        Check(got[19].m is FileSavedMsg { FileName: "a.pdf", Path: "C:\\Users\\x\\Downloads\\a.pdf" }, "file_saved");
        Check(got[20].m is FileFailedMsg { Error: "mạng" }, "file_failed");
        Check(got[21].m is SyncProgressMsg { Kind: "phone", Percent: 70, Status: "Đang đồng bộ" }, "sync_progress");
        Check(got[22].m is SyncDoneMsg { Kind: "groups", Added: 12, Cancelled: false, Error: null }, "sync_done");

        // Forward compatibility: unknown or malformed input must be ignored, not crash.
        Check(HostClient.Decode("{\"type\":\"from_the_future\",\"x\":1}") == null, "unknown type ignored");
        Check(HostClient.Decode("not json") == null, "garbage ignored");
        Check(HostClient.Decode("{}") == null, "missing type ignored");

        var cmds = new object[]
        {
            new Cmd.Hello("tok", HostClient.Protocol), new Cmd.Ping(), new Cmd.RequestQr(),
            new Cmd.RefreshThreads(), new Cmd.SendMessage("123", "xin chào", false), new Cmd.OpenThread("t1", true),
            new Cmd.LoadOlder("t1", false), new Cmd.SaveMedia("t1", "m1"), new Cmd.DownloadFile("t1", "m1"), new Cmd.SyncPhone(), new Cmd.ResendPhoneSync(),
            new Cmd.CancelPhoneSync(), new Cmd.SyncGroups(), new Cmd.CancelGroupSync(), new Cmd.Shutdown(),
        };
        File.WriteAllLines(Path.Combine(dir, "client_cmds.ndjson"), cmds.Select(HostClient.Encode));
        Console.WriteLine(string.Join("\n", cmds.Select(HostClient.Encode)));
        Console.WriteLine(fails == 0 ? "C# contract: ok" : $"C# contract: {fails} FAILED");
        return fails == 0 ? 0 : 1;
    }
}
