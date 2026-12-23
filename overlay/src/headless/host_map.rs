//! Translate upstream worker events into the host wire protocol.

use base64::Engine;
use eframe::egui;

use super::host_api;
use super::host_media::media_of;
use super::host_state::{self, Shared, State};
use super::proto::{HostMsg, MessageDto, ThreadDto};
use super::GuiEvent;
use crate::chat::{ChatMessage, Thread};

/// Text to show for a message. Media messages carry no text, so name what they are instead of
/// leaving an empty bubble.
fn display_text(m: &ChatMessage) -> String {
    if !m.text.trim().is_empty() {
        return m.text.clone();
    }
    if m.sticker_id.is_some() {
        return "[Nhãn dán]".to_string();
    }
    if m.photo_original_url.is_some() || m.media_size.is_some() {
        return "[Hình ảnh]".to_string();
    }
    if let Some(url) = &m.link_url {
        return url.clone();
    }
    if m.location.is_some() {
        return "[Vị trí]".to_string();
    }
    String::new()
}

/// Upstream's rule for a sender being a name rather than an id or a placeholder.
fn displayable_sender(raw: &str) -> String {
    let t = raw.trim();
    let ok = !t.is_empty()
        && t != "0"
        && !t.starts_with("Hội thoại ")
        && !t.starts_with("Người dùng ")
        && !t.bytes().all(|b| b.is_ascii_digit())
        && !crate::sync_proto::is_opaque_global_sender_id(t);
    if ok { t.to_string() } else { String::new() }
}

fn one_line(s: &str) -> String {
    s.lines().next().unwrap_or("").chars().take(80).collect()
}

fn thread_dto(t: &Thread, limit: usize) -> ThreadDto {
    let mut msgs: Vec<&ChatMessage> = t.messages.iter().collect();
    msgs.sort_by_key(|m| m.ts);
    let skip = msgs.len().saturating_sub(limit);
    let preview = if t.preview.trim().is_empty() {
        msgs.last().map(|m| one_line(&display_text(m))).unwrap_or_default()
    } else {
        t.preview.clone()
    };
    ThreadDto {
        id: t.id.clone(),
        name: t.name.clone(),
        preview,
        time: t.time.clone(),
        avatar: t.avatar.clone(),
        is_group: t.is_group,
        badge: t.unread.badge(t.is_group),
        pinned: t.presentation.pinned,
        muted: t.presentation.muted || t.unread.is_muted(),
        mention: t.unread.has_unread_mentions(),
        messages: msgs
            .into_iter()
            .skip(skip)
            .map(|m| {
                let media = media_of(m);
                MessageDto {
                    id: m.id.clone(),
                    sender: displayable_sender(&m.sender),
                    // With media the placeholder text is replaced by the caption (often empty).
                    text: match &media {
                        Some(info) => info.caption.clone(),
                        None => display_text(m),
                    },
                    time: m.time.clone(),
                    ts: m.ts,
                    is_outgoing: m.is_outgoing,
                    client_message_id: m.client_message_id.clone(),
                    media: media.as_ref().map(|info| info.dto()),
                }
            })
            .collect(),
    }
}

fn dtos(state: &State, ids: &[String]) -> Vec<ThreadDto> {
    ids.iter()
        .filter_map(|id| state.get(id).map(|t| thread_dto(t, state.view_limit(id))))
        .collect()
}

/// Merge `updates` into the host state and report the touched conversations in full.
fn threads_msg(
    state: &Shared,
    source: &str,
    account: String,
    epoch: u64,
    updates: Vec<Thread>,
    window_edge: Option<i64>,
) -> Vec<HostMsg> {
    let mut s = host_state::lock(state);
    let ids = s.apply(updates, window_edge, source == "live");
    if ids.is_empty() {
        return Vec::new();
    }
    // Messages that arrive in the conversation being viewed are read as they land.
    if let Some(open) = s.selected.clone() {
        if ids.contains(&open) {
            s.mark_read(&open);
        }
    }
    vec![HostMsg::Threads {
        source: source.to_string(),
        account,
        epoch,
        threads: dtos(&s, &ids),
    }]
}

/// "Load more": widen the window and show what the mirror already holds, without waiting for
/// the server (which has nothing to add for one-to-one chats).
pub fn widen_view(state: &Shared, thread_id: &str) -> Option<HostMsg> {
    let mut s = host_state::lock(state);
    s.widen_view(thread_id);
    s.get(thread_id)?;
    Some(HostMsg::Threads {
        source: "local".to_string(),
        account: s.uin.clone(),
        epoch: crate::account_manager::account_epoch(),
        threads: dtos(&s, &[thread_id.to_string()]),
    })
}

fn qr_png_base64(img: &egui::ColorImage) -> Option<String> {
    let [w, h] = img.size;
    let mut raw = Vec::with_capacity(w.checked_mul(h)?.checked_mul(4)?);
    for p in &img.pixels {
        raw.extend_from_slice(&p.to_array());
    }
    let rgba = image::RgbaImage::from_raw(u32::try_from(w).ok()?, u32::try_from(h).ok()?, raw)?;
    let mut out = std::io::Cursor::new(Vec::new());
    rgba.write_to(&mut out, image::ImageFormat::Png).ok()?;
    Some(base64::engine::general_purpose::STANDARD.encode(out.into_inner()))
}

pub fn map_event(state: &Shared, ev: GuiEvent) -> Vec<HostMsg> {
    let variant = ev.variant_name();
    match ev {
        GuiEvent::QrReady { qr_image, .. } => vec![match qr_png_base64(&qr_image) {
            Some(png_base64) => HostMsg::Qr { png_base64 },
            None => HostMsg::QrFailed { message: "qr_encode_failed".to_string() },
        }],
        GuiEvent::QrScanned { name } => vec![HostMsg::QrScanned { name }],
        GuiEvent::QrFailed(message) => vec![HostMsg::QrFailed { message }],
        GuiEvent::LoginSuccess { name, uin, avatar } => {
            host_state::lock(state).uin = uin.clone();
            vec![HostMsg::LoginSuccess { name, uin, avatar }]
        }
        GuiEvent::LoginFailed(message) => vec![HostMsg::LoginFailed { message }],

        GuiEvent::ThreadsUpdated { account, epoch, threads } => {
            threads_msg(state, "threads", account, epoch, threads, None)
        }
        GuiEvent::SyncThreadsUpdated { account, epoch, threads } => {
            threads_msg(state, "sync", account, epoch, threads, None)
        }
        GuiEvent::StartupThreadsLoaded { account, epoch, threads } => {
            threads_msg(state, "startup", account, epoch, threads, None)
        }
        GuiEvent::LiveThreadsUpdated { account, epoch, threads } => {
            threads_msg(state, "live", account, epoch, threads, None)
        }
        GuiEvent::HistoryThreadsLoaded { threads, account_uin, epoch, window_edge_ts, .. } => {
            threads_msg(state, "history", account_uin, epoch, threads, window_edge_ts)
        }
        GuiEvent::LocalHistoryLoaded { request, thread } => match thread {
            Some(t) => {
                let account = request.account().to_string();
                threads_msg(state, "local", account, request.epoch(), vec![t], None)
            }
            None => vec![HostMsg::HistoryFailed { thread_id: request.thread_id().to_string() }],
        },
        GuiEvent::PhoneSyncFinished {
            uin, threads, added, cancelled, failure_reason, error, ..
        } => {
            let epoch = crate::account_manager::account_epoch();
            let mut out = threads_msg(state, "phone_sync", uin, epoch, threads, None);
            out.push(HostMsg::SyncDone {
                kind: "phone".to_string(),
                added: added as u64,
                cancelled,
                error: error.or_else(|| failure_reason.map(|r| format!("{r:?}"))),
            });
            // Sync wrote new rows to SQLite: re-read the conversation the user is looking at.
            let open = host_state::lock(state).selected_target();
            if let Some((id, is_group)) = open {
                host_api::open_thread(state, &id, is_group, false);
            }
            out
        }

        GuiEvent::HistoryReachedStart { thread_id, .. } => {
            host_state::lock(state).reached_start.insert(thread_id);
            Vec::new()
        }
        GuiEvent::HistoryLoadFinished { thread_id, completed, .. } => {
            let reached_start = host_state::lock(state).reached_start.remove(&thread_id);
            vec![HostMsg::HistoryDone { thread_id, completed, reached_start }]
        }

        GuiEvent::FileDownloaded(res) | GuiEvent::MediaSaved { result: res, .. } => vec![match res {
            Ok((file_name, path)) => HostMsg::FileSaved { file_name, path },
            Err(error) => HostMsg::FileFailed { error },
        }],

        GuiEvent::StatusUpdate(message) => vec![HostMsg::Status { message }],
        GuiEvent::HistoryStatusUpdate { text, .. } => vec![HostMsg::Status { message: text }],
        GuiEvent::PhoneSyncProgress { progress, status, .. } => vec![HostMsg::SyncProgress {
            kind: "phone".to_string(),
            percent: (progress.clamp(0.0, 1.0) * 100.0).round() as u8,
            status,
        }],
        GuiEvent::SyncFinished { added, errors, cancelled } => vec![HostMsg::SyncDone {
            kind: "groups".to_string(),
            added: added as u64,
            cancelled,
            error: errors.into_iter().next(),
        }],

        GuiEvent::MessageSent { client_message_id, thread_id, text, msg_id } => {
            vec![HostMsg::MessageSent { thread_id, msg_id, client_message_id, text }]
        }
        GuiEvent::SendFailed { thread_id, error, .. } => vec![HostMsg::SendFailed { thread_id, error }],
        GuiEvent::SessionExpired(message) => vec![HostMsg::SessionExpired { message }],
        GuiEvent::SessionUnreachable(message) => vec![HostMsg::SessionUnreachable { message }],
        GuiEvent::LoggedOut => vec![HostMsg::LoggedOut],
        _ => vec![HostMsg::Unmapped { name: variant.to_string() }],
    }
}
