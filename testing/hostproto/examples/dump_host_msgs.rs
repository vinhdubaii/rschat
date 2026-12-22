//! Prints one sample line per `HostMsg` variant, for the cross-language contract test.
use hostproto_tests::proto::*;

fn main() {
    let msg = MessageDto {
        id: "m1".into(), sender: "42".into(), text: "xin chào \"bạn\"\nhai dòng".into(),
        time: "10:05".into(), ts: 1_766_000_000_123, is_outgoing: true, client_message_id: "c-9".into(),
        media: Some(MediaDto { kind: "photo".into(), thumb_url: Some("https://example.invalid/t.jpg".into()), url: Some("https://example.invalid/f.jpg".into()), file_name: String::new(), width: 320, height: 240 }),
    };
    let thread = ThreadDto {
        id: "t1".into(), name: "Nhóm A".into(), preview: "xin chào".into(), time: "10:05".into(),
        avatar: Some("https://example.invalid/a.png".into()), is_group: true,
        badge: Some("3".into()), pinned: true, muted: false, mention: true, messages: vec![msg],
    };
    let all = vec![
        HostMsg::Ready { protocol: 1, app_version: "0.1.9".into(), logged_in: true, uin: Some("123".into()), name: Some("An".into()) },
        HostMsg::Ready { protocol: 1, app_version: "0.1.9".into(), logged_in: false, uin: None, name: None },
        HostMsg::Pong,
        HostMsg::Error { code: "unauthorized".into() },
        HostMsg::Qr { png_base64: "iVBORw0KGgo=".into() },
        HostMsg::QrScanned { name: "An".into() },
        HostMsg::QrFailed { message: "hết hạn".into() },
        HostMsg::LoginSuccess { name: "An".into(), uin: "123".into(), avatar: None },
        HostMsg::LoginFailed { message: "sai".into() },
        HostMsg::Threads { source: "live".into(), account: "123".into(), epoch: 18_446_744_073_709_551_000, threads: vec![thread] },
        HostMsg::Status { message: "đang đồng bộ".into() },
        HostMsg::MessageSent { thread_id: "t1".into(), msg_id: "m2".into(), client_message_id: "c-9".into(), text: "hi".into() },
        HostMsg::SendFailed { thread_id: "t1".into(), error: "mạng".into() },
        HostMsg::SessionExpired { message: "hết hạn".into() },
        HostMsg::SessionUnreachable { message: "offline".into() },
        HostMsg::LoggedOut,
        HostMsg::Unmapped { name: "CallStateChanged".into() },
        HostMsg::HistoryFailed { thread_id: "t1".into() },
        HostMsg::HistoryDone { thread_id: "t1".into(), completed: true, reached_start: true },
        HostMsg::FileSaved { file_name: "a.pdf".into(), path: "C:\\Users\\x\\Downloads\\a.pdf".into() },
        HostMsg::FileFailed { error: "mạng".into() },
        HostMsg::SyncProgress { kind: "phone".into(), percent: 70, status: "Đang đồng bộ".into() },
        HostMsg::SyncDone { kind: "groups".into(), added: 12, cancelled: false, error: None },
    ];
    for m in all {
        print!("{}", m.to_line());
    }
}
