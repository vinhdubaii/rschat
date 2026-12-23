//! Wire protocol between the host and the WinUI front-end: one JSON object per line (NDJSON).
//!
//! Pure data and parsing, deliberately free of upstream types, so it can be unit-tested without
//! compiling the whole core. Anything not listed in `ClientMsg` is rejected by construction:
//! this enum *is* the command allow-list (there is no way to reach e.g. the updater).

use serde::{Deserialize, Serialize};
use subtle::ConstantTimeEq;

pub const PROTOCOL: u32 = 1;
/// Longest accepted client line; the host never buffers more than this per command.
pub const MAX_LINE_BYTES: usize = 1 << 20;
pub const MAX_TEXT_CHARS: usize = 20_000;
pub const MAX_ID_CHARS: usize = 64;
pub const MAX_MSG_ID_CHARS: usize = 128;
/// Newest messages included per thread in a `threads` event; each "load more" adds as many.
pub const MAX_MESSAGES_PER_THREAD: usize = 100;

/// Front-end -> host.
#[derive(Debug, Clone, PartialEq, Eq, Deserialize)]
#[serde(tag = "type", rename_all = "snake_case")]
pub enum ClientMsg {
    Hello { token: String, protocol: u32 },
    Ping,
    RequestQr,
    RefreshThreads,
    SendMessage { to_id: String, text: String, is_group: bool },
    /// The front-end opened a conversation: load its stored messages and fetch newer ones.
    OpenThread { thread_id: String, is_group: bool },
    /// "Load more" in an open conversation: reach further back than what is already held.
    LoadOlder { thread_id: String, is_group: bool },
    /// Ask the phone to send recent personal and group messages (Sync V2/V1); needs a confirm there.
    SyncPhone,
    /// Save a photo or video of a message into the downloads folder.
    SaveMedia { thread_id: String, msg_id: String },
    /// Download the file attached to a message into the downloads folder.
    DownloadFile { thread_id: String, msg_id: String },
    /// Cancel the running phone sync and send a fresh request.
    ResendPhoneSync,
    CancelPhoneSync,
    /// Page group and Cloud history back from the server into the local store.
    SyncGroups,
    CancelGroupSync,
    Shutdown,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum ProtoError {
    TooLong,
    NotUtf8,
    /// Deliberately carries no detail: serde messages can echo field values.
    InvalidJson,
    BadField(&'static str),
}

impl ProtoError {
    pub fn code(self) -> &'static str {
        match self {
            ProtoError::TooLong => "line_too_long",
            ProtoError::NotUtf8 => "not_utf8",
            ProtoError::InvalidJson => "invalid_json",
            ProtoError::BadField(_) => "bad_field",
        }
    }
}

impl ClientMsg {
    fn validate(&self) -> Result<(), ProtoError> {
        let id_ok = |id: &str| !id.is_empty() && id.chars().count() <= MAX_ID_CHARS;
        match self {
            ClientMsg::SendMessage { to_id, text, .. } => {
                if !id_ok(to_id) {
                    return Err(ProtoError::BadField("to_id"));
                }
                if text.trim().is_empty() || text.chars().count() > MAX_TEXT_CHARS {
                    return Err(ProtoError::BadField("text"));
                }
            }
            ClientMsg::OpenThread { thread_id, .. } | ClientMsg::LoadOlder { thread_id, .. } => {
                if !id_ok(thread_id) {
                    return Err(ProtoError::BadField("thread_id"));
                }
            }
            ClientMsg::SaveMedia { thread_id, msg_id } | ClientMsg::DownloadFile { thread_id, msg_id } => {
                if !id_ok(thread_id) {
                    return Err(ProtoError::BadField("thread_id"));
                }
                if msg_id.is_empty() || msg_id.chars().count() > MAX_MSG_ID_CHARS {
                    return Err(ProtoError::BadField("msg_id"));
                }
            }
            _ => {}
        }
        Ok(())
    }
}

/// Parse one client line (without or with its trailing newline).
pub fn parse_client_line(raw: &[u8]) -> Result<ClientMsg, ProtoError> {
    if raw.len() > MAX_LINE_BYTES {
        return Err(ProtoError::TooLong);
    }
    let s = std::str::from_utf8(raw).map_err(|_| ProtoError::NotUtf8)?;
    let msg: ClientMsg = serde_json::from_str(s.trim()).map_err(|_| ProtoError::InvalidJson)?;
    msg.validate()?;
    Ok(msg)
}

/// Constant-time token comparison (the token is the only thing guarding the pipe).
pub fn token_matches(expected: &str, got: &str) -> bool {
    bool::from(expected.as_bytes().ct_eq(got.as_bytes()))
}

/// A photo, file or video attached to a message.
#[derive(Debug, Clone, PartialEq, Eq, Serialize)]
pub struct MediaDto {
    /// "photo", "file" or "video".
    pub kind: String,
    /// Small preview image (https, already converted to a format Windows can show).
    pub thumb_url: Option<String>,
    /// Full-size image for the viewer (photos), or the download target's presence (files, videos).
    pub url: Option<String>,
    pub file_name: String,
    pub width: u32,
    pub height: u32,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize)]
pub struct MessageDto {
    pub id: String,
    /// Display name of the sender, or empty when upstream only knows an opaque id.
    pub sender: String,
    pub text: String,
    pub time: String,
    pub ts: i64,
    pub is_outgoing: bool,
    pub client_message_id: String,
    pub media: Option<MediaDto>,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize)]
pub struct ThreadDto {
    pub id: String,
    pub name: String,
    pub preview: String,
    pub time: String,
    pub avatar: Option<String>,
    pub is_group: bool,
    /// Unread badge: `None` = no badge, `Some("")` = a dot (muted or marked unread), else the count.
    pub badge: Option<String>,
    pub pinned: bool,
    pub muted: bool,
    /// An unread message mentions the user.
    pub mention: bool,
    pub messages: Vec<MessageDto>,
}

/// Host -> front-end.
#[derive(Debug, Clone, PartialEq, Eq, Serialize)]
#[serde(tag = "type", rename_all = "snake_case")]
pub enum HostMsg {
    Ready {
        protocol: u32,
        app_version: String,
        logged_in: bool,
        uin: Option<String>,
        name: Option<String>,
    },
    Pong,
    Error { code: String },
    Qr { png_base64: String },
    QrScanned { name: String },
    QrFailed { message: String },
    LoginSuccess { name: String, uin: String, avatar: Option<String> },
    LoginFailed { message: String },
    Threads { source: String, account: String, epoch: u64, threads: Vec<ThreadDto> },
    Status { message: String },
    MessageSent { thread_id: String, msg_id: String, client_message_id: String, text: String },
    SendFailed { thread_id: String, error: String },
    SessionExpired { message: String },
    SessionUnreachable { message: String },
    LoggedOut,
    /// Stored history for a conversation could not be read.
    HistoryFailed { thread_id: String },
    /// A photo, video or file was saved; `path` is where.
    FileSaved { file_name: String, path: String },
    FileFailed { error: String },
    /// Progress of a bulk sync; `kind` is "phone" or "groups".
    SyncProgress { kind: String, percent: u8, status: String },
    /// A bulk sync ended; `error` is set when it failed.
    SyncDone { kind: String, added: u64, cancelled: bool, error: Option<String> },
    /// A history load for one conversation ended (successfully or not). `reached_start` means
    /// there is nothing older on the server.
    HistoryDone { thread_id: String, completed: bool, reached_start: bool },
    /// An upstream event this host does not translate yet (name only, never the payload).
    Unmapped { name: String },
}

impl HostMsg {
    /// Serialize as one NDJSON line, newline included.
    pub fn to_line(&self) -> String {
        let mut s = serde_json::to_string(self)
            .unwrap_or_else(|_| r#"{"type":"error","code":"serialize"}"#.to_string());
        s.push('\n');
        s
    }
}
