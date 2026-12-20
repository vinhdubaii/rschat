//! Translate upstream worker events into the host wire protocol.

use base64::Engine;
use eframe::egui;

use super::proto::{HostMsg, MessageDto, ThreadDto, MAX_MESSAGES_PER_THREAD};
use super::GuiEvent;
use crate::chat::Thread;

fn thread_dto(t: &Thread) -> ThreadDto {
    let mut msgs: Vec<&crate::chat::ChatMessage> = t.messages.iter().collect();
    msgs.sort_by_key(|m| m.ts);
    let skip = msgs.len().saturating_sub(MAX_MESSAGES_PER_THREAD);
    ThreadDto {
        id: t.id.clone(),
        name: t.name.clone(),
        preview: t.preview.clone(),
        time: t.time.clone(),
        avatar: t.avatar.clone(),
        is_group: t.is_group,
        messages: msgs
            .into_iter()
            .skip(skip)
            .map(|m| MessageDto {
                id: m.id.clone(),
                sender: m.sender.clone(),
                text: m.text.clone(),
                time: m.time.clone(),
                ts: m.ts,
                is_outgoing: m.is_outgoing,
                client_message_id: m.client_message_id.clone(),
            })
            .collect(),
    }
}

fn threads_msg(source: &str, account: String, epoch: u64, threads: &[Thread]) -> HostMsg {
    HostMsg::Threads {
        source: source.to_string(),
        account,
        epoch,
        threads: threads.iter().map(thread_dto).collect(),
    }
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

pub fn map_event(ev: GuiEvent) -> HostMsg {
    let variant = ev.variant_name();
    match ev {
        GuiEvent::QrReady { qr_image, .. } => match qr_png_base64(&qr_image) {
            Some(png_base64) => HostMsg::Qr { png_base64 },
            None => HostMsg::QrFailed { message: "qr_encode_failed".to_string() },
        },
        GuiEvent::QrScanned { name } => HostMsg::QrScanned { name },
        GuiEvent::QrFailed(message) => HostMsg::QrFailed { message },
        GuiEvent::LoginSuccess { name, uin, avatar } => HostMsg::LoginSuccess { name, uin, avatar },
        GuiEvent::LoginFailed(message) => HostMsg::LoginFailed { message },
        GuiEvent::ThreadsUpdated { account, epoch, threads } => {
            threads_msg("threads", account, epoch, &threads)
        }
        GuiEvent::SyncThreadsUpdated { account, epoch, threads } => {
            threads_msg("sync", account, epoch, &threads)
        }
        GuiEvent::StartupThreadsLoaded { account, epoch, threads } => {
            threads_msg("startup", account, epoch, &threads)
        }
        GuiEvent::LiveThreadsUpdated { account, epoch, threads } => {
            threads_msg("live", account, epoch, &threads)
        }
        GuiEvent::HistoryThreadsLoaded { threads, account_uin, epoch, .. } => {
            threads_msg("history", account_uin, epoch, &threads)
        }
        GuiEvent::StatusUpdate(message) => HostMsg::Status { message },
        GuiEvent::MessageSent { client_message_id, thread_id, text, msg_id } => {
            HostMsg::MessageSent { thread_id, msg_id, client_message_id, text }
        }
        GuiEvent::SendFailed { thread_id, error, .. } => HostMsg::SendFailed { thread_id, error },
        GuiEvent::SessionExpired(message) => HostMsg::SessionExpired { message },
        GuiEvent::SessionUnreachable(message) => HostMsg::SessionUnreachable { message },
        GuiEvent::LoggedOut => HostMsg::LoggedOut,
        _ => HostMsg::Unmapped { name: variant.to_string() },
    }
}
