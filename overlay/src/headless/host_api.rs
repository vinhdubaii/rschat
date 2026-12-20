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

/// What upstream's UI does when a conversation is opened (or "Tải thêm" is clicked):
/// read the stored page from SQLite and, in the background, page more back from the server.
/// Both answers come back as events and are merged by the host state.
pub fn open_thread(state: &Shared, thread_id: &str, is_group: bool, older: bool) -> bool {
    let (uin, have, seq) = {
        let mut s = host_state::lock(state);
        if !older {
            s.selected = Some(thread_id.to_string());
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
