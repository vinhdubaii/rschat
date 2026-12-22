use hostproto_tests::proto::*;

#[test]
fn parses_every_allowed_command() {
    assert_eq!(
        parse_client_line(br#"{"type":"hello","token":"abc","protocol":1}"#).unwrap(),
        ClientMsg::Hello { token: "abc".into(), protocol: 1 }
    );
    assert_eq!(parse_client_line(b"{\"type\":\"ping\"}\n").unwrap(), ClientMsg::Ping);
    assert_eq!(parse_client_line(br#"{"type":"request_qr"}"#).unwrap(), ClientMsg::RequestQr);
    assert_eq!(parse_client_line(br#"{"type":"refresh_threads"}"#).unwrap(), ClientMsg::RefreshThreads);
    assert_eq!(parse_client_line(br#"{"type":"shutdown"}"#).unwrap(), ClientMsg::Shutdown);
    assert_eq!(
        parse_client_line(br#"{"type":"save_media","thread_id":"t1","msg_id":"m1"}"#).unwrap(),
        ClientMsg::SaveMedia { thread_id: "t1".into(), msg_id: "m1".into() }
    );
    assert_eq!(
        parse_client_line(br#"{"type":"download_file","thread_id":"t1","msg_id":"m1"}"#).unwrap(),
        ClientMsg::DownloadFile { thread_id: "t1".into(), msg_id: "m1".into() }
    );
    assert_eq!(parse_client_line(br#"{"type":"sync_phone"}"#).unwrap(), ClientMsg::SyncPhone);
    assert_eq!(parse_client_line(br#"{"type":"resend_phone_sync"}"#).unwrap(), ClientMsg::ResendPhoneSync);
    assert_eq!(parse_client_line(br#"{"type":"cancel_phone_sync"}"#).unwrap(), ClientMsg::CancelPhoneSync);
    assert_eq!(parse_client_line(br#"{"type":"sync_groups"}"#).unwrap(), ClientMsg::SyncGroups);
    assert_eq!(parse_client_line(br#"{"type":"cancel_group_sync"}"#).unwrap(), ClientMsg::CancelGroupSync);
    assert_eq!(
        parse_client_line(br#"{"type":"open_thread","thread_id":"t1","is_group":true}"#).unwrap(),
        ClientMsg::OpenThread { thread_id: "t1".into(), is_group: true }
    );
    assert_eq!(
        parse_client_line(br#"{"type":"load_older","thread_id":"t1","is_group":false}"#).unwrap(),
        ClientMsg::LoadOlder { thread_id: "t1".into(), is_group: false }
    );
    assert_eq!(
        parse_client_line(r#"{"type":"send_message","to_id":"123","text":"xin chào","is_group":false}"#.as_bytes()).unwrap(),
        ClientMsg::SendMessage { to_id: "123".into(), text: "xin chào".into(), is_group: false }
    );
}

#[test]
fn update_and_unknown_commands_are_rejected() {
    // The allow-list is the enum: anything else (notably the updater commands) cannot parse.
    for t in ["download_and_apply_update", "check_for_updates", "logout", "exec", ""] {
        let line = format!(r#"{{"type":"{t}"}}"#);
        assert_eq!(parse_client_line(line.as_bytes()), Err(ProtoError::InvalidJson), "{t}");
    }
    assert_eq!(parse_client_line(b"{}"), Err(ProtoError::InvalidJson));
    assert_eq!(parse_client_line(b"not json"), Err(ProtoError::InvalidJson));
}

#[test]
fn error_codes_never_echo_the_input() {
    let secret = "S3CR3T-TOKEN-VALUE";
    let line = format!(r#"{{"type":"hello","token":"{secret}","protocol":"oops"}}"#);
    let err = parse_client_line(line.as_bytes()).unwrap_err();
    assert!(!err.code().contains(secret));
    assert_eq!(err.code(), "invalid_json");
}

#[test]
fn enforces_size_and_encoding_limits() {
    let big = vec![b'a'; MAX_LINE_BYTES + 1];
    assert_eq!(parse_client_line(&big), Err(ProtoError::TooLong));
    assert_eq!(parse_client_line(&[0xff, 0xfe, b'\n']), Err(ProtoError::NotUtf8));
}

#[test]
fn validates_send_message_fields() {
    let long_text = "x".repeat(MAX_TEXT_CHARS + 1);
    let cases = [
        (r#"{"type":"send_message","to_id":"","text":"hi","is_group":false}"#.to_string(), "to_id"),
        (r#"{"type":"send_message","to_id":"1","text":"   ","is_group":false}"#.to_string(), "text"),
        (format!(r#"{{"type":"send_message","to_id":"1","text":"{long_text}","is_group":true}}"#), "text"),
        (format!(r#"{{"type":"send_message","to_id":"{}","text":"a","is_group":true}}"#, "9".repeat(MAX_ID_CHARS + 1)), "to_id"),
    ];
    for (line, field) in cases {
        assert_eq!(parse_client_line(line.as_bytes()), Err(ProtoError::BadField(field)), "{field}");
    }
}

#[test]
fn validates_thread_ids_for_history_commands() {
    for t in ["open_thread", "load_older"] {
        let empty = format!(r#"{{"type":"{t}","thread_id":"","is_group":false}}"#);
        assert_eq!(parse_client_line(empty.as_bytes()), Err(ProtoError::BadField("thread_id")), "{t} empty");
        let long = format!(r#"{{"type":"{t}","thread_id":"{}","is_group":false}}"#, "9".repeat(MAX_ID_CHARS + 1));
        assert_eq!(parse_client_line(long.as_bytes()), Err(ProtoError::BadField("thread_id")), "{t} long");
    }
}

#[test]
fn validates_media_commands() {
    for t in ["save_media", "download_file"] {
        let no_msg = format!(r#"{{"type":"{t}","thread_id":"t1","msg_id":""}}"#);
        assert_eq!(parse_client_line(no_msg.as_bytes()), Err(ProtoError::BadField("msg_id")), "{t} empty msg");
        let long_msg = format!(r#"{{"type":"{t}","thread_id":"t1","msg_id":"{}"}}"#, "9".repeat(MAX_MSG_ID_CHARS + 1));
        assert_eq!(parse_client_line(long_msg.as_bytes()), Err(ProtoError::BadField("msg_id")), "{t} long msg");
        let no_thread = format!(r#"{{"type":"{t}","thread_id":"","msg_id":"m1"}}"#);
        assert_eq!(parse_client_line(no_thread.as_bytes()), Err(ProtoError::BadField("thread_id")), "{t} empty thread");
    }
}

#[test]
fn token_comparison() {
    assert!(token_matches("0123456789abcdef", "0123456789abcdef"));
    assert!(!token_matches("0123456789abcdef", "0123456789abcdeg"));
    assert!(!token_matches("0123456789abcdef", "0123456789abcde"));
    assert!(!token_matches("0123456789abcdef", ""));
    assert!(!token_matches("", "x"));
}

#[test]
fn host_messages_are_single_json_lines() {
    let line = HostMsg::QrScanned { name: "An\nBình".into() }.to_line();
    assert_eq!(line, "{\"type\":\"qr_scanned\",\"name\":\"An\\nBình\"}\n");
    assert_eq!(line.matches('\n').count(), 1, "embedded newlines must be escaped");

    assert_eq!(
        HostMsg::HistoryFailed { thread_id: "t1".into() }.to_line(),
        "{\"type\":\"history_failed\",\"thread_id\":\"t1\"}\n"
    );
    assert_eq!(
        HostMsg::HistoryDone { thread_id: "t1".into(), completed: false, reached_start: true }.to_line(),
        "{\"type\":\"history_done\",\"thread_id\":\"t1\",\"completed\":false,\"reached_start\":true}\n"
    );
    assert_eq!(
        HostMsg::SyncProgress { kind: "phone".into(), percent: 70, status: "x".into() }.to_line(),
        "{\"type\":\"sync_progress\",\"kind\":\"phone\",\"percent\":70,\"status\":\"x\"}\n"
    );
    assert_eq!(
        HostMsg::SyncDone { kind: "groups".into(), added: 3, cancelled: false, error: Some("e".into()) }.to_line(),
        "{\"type\":\"sync_done\",\"kind\":\"groups\",\"added\":3,\"cancelled\":false,\"error\":\"e\"}\n"
    );
    assert_eq!(
        HostMsg::FileSaved { file_name: "a.pdf".into(), path: "C:\\d\\a.pdf".into() }.to_line(),
        "{\"type\":\"file_saved\",\"file_name\":\"a.pdf\",\"path\":\"C:\\\\d\\\\a.pdf\"}\n"
    );
    assert_eq!(
        HostMsg::FileFailed { error: "e".into() }.to_line(),
        "{\"type\":\"file_failed\",\"error\":\"e\"}\n"
    );
    assert_eq!(HostMsg::Pong.to_line(), "{\"type\":\"pong\"}\n");
    assert_eq!(HostMsg::LoggedOut.to_line(), "{\"type\":\"logged_out\"}\n");
    assert_eq!(
        HostMsg::Unmapped { name: "CallStateChanged".into() }.to_line(),
        "{\"type\":\"unmapped\",\"name\":\"CallStateChanged\"}\n"
    );
    let ready = HostMsg::Ready { protocol: 1, app_version: "0.1".into(), logged_in: false, uin: None, name: None }.to_line();
    assert_eq!(ready, "{\"type\":\"ready\",\"protocol\":1,\"app_version\":\"0.1\",\"logged_in\":false,\"uin\":null,\"name\":null}\n");
}
