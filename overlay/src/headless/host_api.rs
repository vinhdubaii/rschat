//! Thin public surface over upstream's session worker for the headless host binary.

use std::sync::mpsc::{channel, Receiver};

use eframe::egui;

use super::worker::{spawn_session_worker, WORKER_TX};
use super::{GuiEvent, GuiTx, WorkerCmd};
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
