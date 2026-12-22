//! Decide whether a message carries a photo, file or video, and which URLs go with it.
//!
//! Upstream spreads this over its egui renderer; this keeps the parts the front-end needs, using
//! upstream's own URL checks so only addresses its UI would also load are ever handed out.

use crate::chat::{is_safe_external_image_url, is_zalo_photo_cdn_url, ChatMessage};
use crate::message_model::MessageKind;

use super::proto::MediaDto;

pub(super) struct MediaInfo {
    pub kind: &'static str,
    pub thumb: Option<String>,
    pub full: Option<String>,
    pub name: String,
    pub width: u32,
    pub height: u32,
    /// Text typed with the media, without the "[Hình ảnh]"-style placeholder.
    pub caption: String,
    /// Address the worker downloads from when the user saves it.
    pub target: Option<String>,
}

impl MediaInfo {
    pub fn dto(&self) -> MediaDto {
        MediaDto {
            kind: self.kind.to_string(),
            thumb_url: self.thumb.clone(),
            url: if self.kind == "photo" { self.full.clone() } else { self.target.clone() },
            file_name: self.name.clone(),
            width: self.width,
            height: self.height,
        }
    }
}

fn usable(url: &str) -> bool {
    let u = url.trim();
    !u.is_empty()
        && !u.to_ascii_lowercase().contains("/renewmedia")
        && (is_zalo_photo_cdn_url(u) || is_safe_external_image_url(u))
}

/// First usable URL among `candidates`; the JPEG XL variant Windows cannot show is swapped for
/// the JPEG one when `for_display`.
fn pick(candidates: &[Option<&str>], for_display: bool) -> Option<String> {
    candidates.iter().flatten().find(|u| usable(u)).map(|u| {
        if for_display { crate::store::jxl_to_jpg_url(u) } else { u.trim().to_string() }
    })
}

fn strip_marker<'a>(text: &'a str, marker: &str) -> &'a str {
    text.trim().strip_prefix(marker).unwrap_or(text).trim()
}

pub(super) fn media_of(m: &ChatMessage) -> Option<MediaInfo> {
    let text = m.text.trim();
    let recalled = text == "[Tin nhắn đã thu hồi]" || text.starts_with("[Đã thu hồi]");
    if recalled || m.sticker_id.is_some() || m.kind == MessageKind::Location {
        return None;
    }

    let [w, h] = m.media_size.unwrap_or([0, 0]);
    let link = m.link_url.as_deref();
    let thumb = m.link_thumb.as_deref();
    let orig = m.photo_original_url.as_deref();
    let non_empty = |u: Option<&str>| u.map(str::trim).filter(|u| !u.is_empty() && u.starts_with("http")).map(str::to_string);

    if m.kind == MessageKind::File || text.starts_with("[Tập tin]") {
        let name = strip_marker(text, "[Tập tin]");
        return Some(MediaInfo {
            kind: "file",
            thumb: None,
            full: None,
            name: if name.is_empty() { "Tập tin".to_string() } else { name.to_string() },
            width: 0,
            height: 0,
            caption: String::new(),
            target: non_empty(m.backup_media_ref.as_deref()).or_else(|| non_empty(link)),
        });
    }

    if m.kind == MessageKind::Video || text == "[Video]" || text.starts_with("[Video] ") {
        return Some(MediaInfo {
            kind: "video",
            thumb: pick(&[thumb], true),
            full: None,
            name: String::new(),
            width: w,
            height: h,
            caption: strip_marker(text, "[Video]").to_string(),
            target: non_empty(link),
        });
    }

    let photo = m.kind == MessageKind::Photo
        || text == "[Hình ảnh]"
        || text.starts_with("[Hình ảnh] ")
        || m.link_src.as_deref() == Some("Hình ảnh Zalo");
    if photo {
        let full = pick(&[orig, link, thumb], true);
        let small = pick(&[thumb, link, orig], true).or_else(|| full.clone());
        if small.is_none() && full.is_none() {
            return None; // nothing safe to show: leave the text placeholder
        }
        return Some(MediaInfo {
            kind: "photo",
            thumb: small,
            full,
            name: String::new(),
            width: w,
            height: h,
            caption: strip_marker(text, "[Hình ảnh]").to_string(),
            target: pick(&[orig, link, thumb], false),
        });
    }
    None
}
