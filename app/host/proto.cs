using System.Text.Json;

namespace rschat;

// Wire protocol, version 1. Mirrors overlay/src/headless/proto.rs; see docs/protocol.md.
// Field names travel as snake_case, mapped by the serializer options in HostClient.

/// A photo, file or video on a message. Kind is "photo", "file" or "video".
public sealed record MediaDto(string Kind, string? ThumbUrl, string? Url, string FileName, int Width, int Height);

public sealed record MessageDto(string Id, string Sender, string Text, string Time, long Ts, bool IsOutgoing, string ClientMessageId, MediaDto? Media);

public sealed record ThreadDto(string Id, string Name, string Preview, string Time, string? Avatar, bool IsGroup, string? Badge, bool Pinned, bool Muted, bool Mention, List<MessageDto> Messages);

/// Host -> front-end.
public abstract record HostMsg
{
    /// Null for a line that is not valid JSON or has a type this build does not know:
    /// a newer host must not crash an older front-end.
    public static HostMsg? Parse(string line, JsonSerializerOptions opt)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            if (!doc.RootElement.TryGetProperty("type", out var t))
                return null;
            return t.GetString() switch
            {
                "ready" => JsonSerializer.Deserialize<ReadyMsg>(line, opt),
                "pong" => new PongMsg(),
                "error" => JsonSerializer.Deserialize<ErrorMsg>(line, opt),
                "qr" => JsonSerializer.Deserialize<QrMsg>(line, opt),
                "qr_scanned" => JsonSerializer.Deserialize<QrScannedMsg>(line, opt),
                "qr_failed" => JsonSerializer.Deserialize<QrFailedMsg>(line, opt),
                "login_success" => JsonSerializer.Deserialize<LoginSuccessMsg>(line, opt),
                "login_failed" => JsonSerializer.Deserialize<LoginFailedMsg>(line, opt),
                "threads" => JsonSerializer.Deserialize<ThreadsMsg>(line, opt),
                "status" => JsonSerializer.Deserialize<StatusMsg>(line, opt),
                "message_sent" => JsonSerializer.Deserialize<MessageSentMsg>(line, opt),
                "send_failed" => JsonSerializer.Deserialize<SendFailedMsg>(line, opt),
                "session_expired" => JsonSerializer.Deserialize<SessionExpiredMsg>(line, opt),
                "session_unreachable" => JsonSerializer.Deserialize<SessionUnreachableMsg>(line, opt),
                "logged_out" => new LoggedOutMsg(),
                "file_saved" => JsonSerializer.Deserialize<FileSavedMsg>(line, opt),
                "file_failed" => JsonSerializer.Deserialize<FileFailedMsg>(line, opt),
                "sync_progress" => JsonSerializer.Deserialize<SyncProgressMsg>(line, opt),
                "sync_done" => JsonSerializer.Deserialize<SyncDoneMsg>(line, opt),
                "history_done" => JsonSerializer.Deserialize<HistoryDoneMsg>(line, opt),
                "history_failed" => JsonSerializer.Deserialize<HistoryFailedMsg>(line, opt),
                "unmapped" => JsonSerializer.Deserialize<UnmappedMsg>(line, opt),
                _ => null,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

public sealed record ReadyMsg(int Protocol, string AppVersion, bool LoggedIn, string? Uin, string? Name) : HostMsg;
public sealed record PongMsg : HostMsg;
public sealed record ErrorMsg(string Code) : HostMsg;
public sealed record QrMsg(string PngBase64) : HostMsg;
public sealed record QrScannedMsg(string Name) : HostMsg;
public sealed record QrFailedMsg(string Message) : HostMsg;
public sealed record LoginSuccessMsg(string Name, string Uin, string? Avatar) : HostMsg;
public sealed record LoginFailedMsg(string Message) : HostMsg;
public sealed record ThreadsMsg(string Source, string Account, ulong Epoch, List<ThreadDto> Threads) : HostMsg;
public sealed record StatusMsg(string Message) : HostMsg;
public sealed record MessageSentMsg(string ThreadId, string MsgId, string ClientMessageId, string Text) : HostMsg;
public sealed record SendFailedMsg(string ThreadId, string Error) : HostMsg;
public sealed record SessionExpiredMsg(string Message) : HostMsg;
public sealed record SessionUnreachableMsg(string Message) : HostMsg;
public sealed record LoggedOutMsg : HostMsg;
public sealed record HistoryFailedMsg(string ThreadId) : HostMsg;
public sealed record FileSavedMsg(string FileName, string Path) : HostMsg;
public sealed record FileFailedMsg(string Error) : HostMsg;
public sealed record SyncProgressMsg(string Kind, int Percent, string Status) : HostMsg;
public sealed record SyncDoneMsg(string Kind, long Added, bool Cancelled, string? Error) : HostMsg;
public sealed record HistoryDoneMsg(string ThreadId, bool Completed, bool ReachedStart) : HostMsg;
public sealed record UnmappedMsg(string Name) : HostMsg;

/// Front-end -> host. The `Type` property is what lands in the JSON "type" field.
public static class Cmd
{
    public sealed record Hello(string Token, int Protocol) { public string Type => "hello"; }
    public sealed record Ping { public string Type => "ping"; }
    public sealed record RequestQr { public string Type => "request_qr"; }
    public sealed record RefreshThreads { public string Type => "refresh_threads"; }
    public sealed record SendMessage(string ToId, string Text, bool IsGroup) { public string Type => "send_message"; }
    public sealed record OpenThread(string ThreadId, bool IsGroup) { public string Type => "open_thread"; }
    public sealed record LoadOlder(string ThreadId, bool IsGroup) { public string Type => "load_older"; }
    public sealed record SaveMedia(string ThreadId, string MsgId) { public string Type => "save_media"; }
    public sealed record DownloadFile(string ThreadId, string MsgId) { public string Type => "download_file"; }
    public sealed record SyncPhone { public string Type => "sync_phone"; }
    public sealed record ResendPhoneSync { public string Type => "resend_phone_sync"; }
    public sealed record CancelPhoneSync { public string Type => "cancel_phone_sync"; }
    public sealed record SyncGroups { public string Type => "sync_groups"; }
    public sealed record CancelGroupSync { public string Type => "cancel_group_sync"; }
    public sealed record Shutdown { public string Type => "shutdown"; }
}
