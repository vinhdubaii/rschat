//! Thin public surface over upstream's session worker for the headless host binary.

use std::sync::mpsc::{channel, Receiver};

use eframe::egui;

use super::host_state::{self, Shared};
use super::worker::{spawn_session_worker, WORKER_TX};
use super::{GuiEvent, GuiTx, LocalHistoryRequest, WorkerCmd};
use crate::session::Session;

/// Start the session worker and return the receiving end of its event stream.
///
/// The `egui::Context` is only a data type here: nothing paints, so its repaint requests are
/// no-ops and the host simply blocks on the returned receiver.
pub fn start(session: Session) -> Receiver<GuiEvent> {
    let (tx, rx) = channel();
    let ctx = egui::Context::default();
    spawn_session_worker(session, GuiTx::new(tx, ctx.clone()), ctx);
    rx
}

/// Queue a command for the worker; `false` when the worker is not running (yet).
pub fn send(cmd: WorkerCmd) -> bool {
    WORKER_TX.get().map(|tx| tx.send(cmd).is_ok()).unwrap_or(false)
}

/// Start (or, with `resend`, restart) a phone sync that prompts the phone. The error is a
/// protocol error code for the front-end.
pub fn sync_phone(state: &Shared, resend: bool) -> Result<(), &'static str> {
    use std::sync::atomic::Ordering;
    if !resend && crate::history_sync::PHONE_SYNC_RUNNING.load(Ordering::Relaxed) {
        return Err("phone_sync_running");
    }
    let threads = host_state::lock(state).snapshot();
    let cmd = if resend {
        WorkerCmd::ResendPhoneSyncRequest { threads }
    } else {
        WorkerCmd::SyncPhoneMessages { threads, send_phone_prompt: true }
    };
    if send(cmd) { Ok(()) } else { Err("worker_unavailable") }
}

pub fn cancel_phone_sync() {
    crate::history_sync::PHONE_SYNC_CANCEL.store(true, std::sync::atomic::Ordering::SeqCst);
}

pub fn sync_groups(state: &Shared) -> Result<(), &'static str> {
    if crate::history_sync::RUNNING.load(std::sync::atomic::Ordering::Relaxed) {
        return Err("sync_running");
    }
    let threads = host_state::lock(state).cloud_targets();
    if send(WorkerCmd::SyncHistory { threads }) { Ok(()) } else { Err("worker_unavailable") }
}

pub fn cancel_group_sync() {
    crate::history_sync::CANCEL.store(true, std::sync::atomic::Ordering::SeqCst);
}

/// Build the worker command that saves the media of one message. The address comes from the
/// message the host itself holds, never from the front-end, so the UI cannot make the host fetch
/// an arbitrary URL.
/// The backup scope is only consulted for `backup-media:` addresses, which this host never
/// produces.
fn media_cmd(state: &Shared, thread_id: &str, msg_id: &str, file: bool) -> Result<WorkerCmd, &'static str> {
    let (uin, info) = {
        let s = host_state::lock(state);
        let m = s.find_message(thread_id, msg_id).ok_or("no_media")?;
        (s.uin.clone(), super::host_media::media_of(m).ok_or("no_media")?)
    };
    let url = info.target.ok_or("no_media")?;
    let backup_scope = std::sync::Arc::new(super::BackupMediaScope {
        account_id: uin,
        generation: 0,
        retired: Default::default(),
    });
    Ok(if file {
        WorkerCmd::DownloadFile { url, file_name: info.name, download_dir: String::new(), backup_scope }
    } else {
        WorkerCmd::SaveMedia {
            url,
            file_name: info.name,
            download_dir: String::new(),
            cached_path: None,
            backup_scope,
        }
    })
}

pub fn save_media(state: &Shared, thread_id: &str, msg_id: &str) -> Result<(), &'static str> {
    let cmd = media_cmd(state, thread_id, msg_id, false)?;
    if send(cmd) { Ok(()) } else { Err("worker_unavailable") }
}

pub fn download_file(state: &Shared, thread_id: &str, msg_id: &str) -> Result<(), &'static str> {
    let cmd = media_cmd(state, thread_id, msg_id, true)?;
    if send(cmd) { Ok(()) } else { Err("worker_unavailable") }
}

/// What upstream's UI does when a conversation is opened (or "Tải thêm" is clicked):
/// read the stored page from SQLite and, in the background, page more back from the server.
/// Both answers come back as events and are merged by the host state.
pub fn open_thread(state: &Shared, thread_id: &str, is_group: bool, older: bool) -> bool {
    let (uin, have, seq) = {
        let mut s = host_state::lock(state);
        if !older {
            s.selected = Some(thread_id.to_string());
            s.mark_read(thread_id);
        }
        (s.uin.clone(), s.have(thread_id), s.next_seq())
    };
    if uin.is_empty() {
        return false;
    }
    let local = !older
        && send(WorkerCmd::LoadLocalHistory(LocalHistoryRequest::new(
            &uin,
            thread_id,
            crate::account_manager::account_epoch(),
            seq,
        )));
    let remote = send(WorkerCmd::LoadGroupHistory {
        group_id: thread_id.to_string(),
        is_group,
        have,
        user_initiated: older,
    });
    local || remote
}
