//! Host-side mirror of the conversation list.
//!
//! Upstream's worker does not send complete conversations: live batches carry only new messages,
//! history pages only older ones, and its own UI folds every delivery into one list with
//! `chat::merge_thread_into`. The host does the same here, so the front-end always receives the
//! merged result and never has to guess how partial deliveries combine.

use std::collections::{HashMap, HashSet};
use std::sync::{Arc, Mutex, MutexGuard};

use crate::chat::{merge_thread_into, Thread};
use crate::history_sync::trim_below_window;

use super::proto::MAX_MESSAGES_PER_THREAD;

pub struct State {
    /// Active account; needed to address history requests.
    pub uin: String,
    /// Conversation the front-end has open, so a finished sync can reload it.
    pub selected: Option<String>,
    /// Conversations whose history walk hit the very first message; reported with the next
    /// "load finished" so the front-end gets one message instead of two.
    pub reached_start: HashSet<String>,
    threads: HashMap<String, Thread>,
    view_limits: HashMap<String, usize>,
    seq: u64,
}

pub type Shared = Arc<Mutex<State>>;

pub fn new_shared(uin: &str) -> Shared {
    Arc::new(Mutex::new(State {
        uin: uin.to_string(),
        selected: None,
        reached_start: HashSet::new(),
        threads: HashMap::new(),
        view_limits: HashMap::new(),
        seq: 0,
    }))
}

/// A poisoned lock only means another thread panicked mid-update; the data is still usable.
pub fn lock(s: &Shared) -> MutexGuard<'_, State> {
    s.lock().unwrap_or_else(|e| e.into_inner())
}

impl State {
    /// Fold `updates` into the mirror and return the ids that were touched, in arrival order.
    /// Placeholder ids (empty or "0") are skipped, as upstream's own UI does.
    ///
    /// With `live`, new incoming messages in a conversation the user is not looking at count as
    /// unread (upstream's own UI keeps that tally outside the merge, so it is redone here).
    pub fn apply(&mut self, updates: Vec<Thread>, window_edge: Option<i64>, live: bool) -> Vec<String> {
        let mut seen = HashSet::new();
        let mut ids = Vec::new();
        for incoming in updates {
            if incoming.id.is_empty() || incoming.id == "0" {
                continue;
            }
            let id = incoming.id.clone();
            // Start from a thread that already carries the id, so the merge treats it as the same
            // conversation from the first delivery on.
            let slot = self.threads.entry(id.clone()).or_insert_with(|| Thread {
                id: id.clone(),
                ..Default::default()
            });
            let known: HashSet<String> = slot.messages.iter().map(|m| m.id.clone()).collect();
            let was_empty = known.is_empty();
            merge_thread_into(slot, incoming, true);
            if let Some(edge) = window_edge {
                trim_below_window(&mut slot.messages, edge);
            }
            let watching = self.selected.as_deref() == Some(id.as_str());
            if live && !was_empty && !watching {
                for m in &slot.messages {
                    let counts = !m.is_outgoing
                        && m.kind != crate::message_model::MessageKind::System
                        && m.unread_policy.counts_unread();
                    if counts && !m.id.is_empty() && !known.contains(&m.id) {
                        slot.unread.unread_ids.insert(m.id.clone());
                    }
                }
            }
            if seen.insert(id.clone()) {
                ids.push(id);
            }
        }
        ids
    }

    /// The user is looking at `id`: everything in it counts as read (locally only; no seen
    /// receipt is sent, so the other side's "Đã xem" is not triggered).
    pub fn mark_read(&mut self, id: &str) {
        let Some(t) = self.threads.get_mut(id) else { return };
        t.unread.read_visible(&t.messages);
        if t.unread.last_seen_id.is_none() {
            t.unread.last_seen_id = t.messages.iter().rev().find(|m| !m.id.is_empty()).map(|m| m.id.clone());
        }
        t.unread.unread_ids.clear();
        t.unread.mention_ids.clear();
        t.unread.marked_unread = false;
    }

    pub fn find_message(&self, thread_id: &str, msg_id: &str) -> Option<&crate::chat::ChatMessage> {
        self.threads.get(thread_id)?.messages.iter().find(|m| m.id == msg_id)
    }

    pub fn get(&self, id: &str) -> Option<&Thread> {
        self.threads.get(id)
    }

    /// How many of the newest messages of `id` the front-end is shown.
    pub fn view_limit(&self, id: &str) -> usize {
        self.view_limits.get(id).copied().unwrap_or(MAX_MESSAGES_PER_THREAD)
    }

    pub fn widen_view(&mut self, id: &str) {
        let next = self.view_limit(id).saturating_add(MAX_MESSAGES_PER_THREAD);
        self.view_limits.insert(id.to_string(), next);
    }

    /// Messages currently held for `id` (what upstream calls `have` when paging back).
    pub fn have(&self, id: &str) -> usize {
        self.threads.get(id).map_or(0, |t| t.messages.len())
    }

    pub fn next_seq(&mut self) -> u64 {
        self.seq = self.seq.wrapping_add(1);
        self.seq
    }

    /// Every conversation we hold, in the shape upstream's phone sync expects.
    pub fn snapshot(&self) -> Vec<Thread> {
        self.threads.values().cloned().collect()
    }

    /// (id, name, is_group) of the conversations whose history lives on the server: groups and
    /// "Cloud của tôi", the same filter upstream's UI applies for its group/cloud sync.
    pub fn cloud_targets(&self) -> Vec<(String, String, bool)> {
        self.threads
            .values()
            .filter(|t| t.is_group || t.name.contains("Cloud của tôi"))
            .map(|t| (t.id.clone(), t.name.clone(), t.is_group))
            .collect()
    }

    pub fn selected_target(&self) -> Option<(String, bool)> {
        let id = self.selected.as_ref()?;
        Some((id.clone(), self.threads.get(id).is_some_and(|t| t.is_group)))
    }
}
