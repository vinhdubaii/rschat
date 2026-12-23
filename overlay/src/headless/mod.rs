//! Headless stand-in for upstream `crate::gui`.
//!
//! The patched `lib.rs` mounts this file as `gui`, so every `crate::gui::...` path used by the
//! core (call, media, worker, ...) keeps resolving while the egui front-end is never compiled.
//! Upstream's worker is mounted unchanged through `#[path]`; the few front-end types it needs are
//! copied verbatim by `tools/gen_headless.py` (`include!` below), so nothing here can drift
//! silently from upstream.

#![allow(dead_code, unused_imports, unused_variables)]

use std::collections::{HashMap, HashSet, VecDeque};
use std::sync::mpsc::{channel, Receiver, Sender};
use std::time::Duration;

use eframe::egui;

use crate::chat::{ChatMessage, Thread};
use crate::logger::{self, FindingLevel, LogEntry, ScanFinding};
use crate::qr::QrLogin;
use crate::session::Session;

#[path = "../gui/attachments.rs"]
pub(crate) mod attachments;
#[path = "../gui/worker.rs"]
pub(crate) mod worker;

pub(crate) mod messages {
    use super::*;
    include!("extracted_messages.rs");
}
pub(crate) mod stickers {
    use super::*;
    include!("extracted_stickers.rs");
}

include!("extracted_gui.rs");
include!("extracted_variant_names.rs");

pub mod host_api;
pub(crate) mod host_media;
pub mod host_state;
pub(crate) mod host_map;
pub mod proto;

pub use host_map::{map_event, widen_view};
pub use worker::WorkerCmd;
use messages::*;
use stickers::*;
use worker::*;
