# Host protocol (version 1)

Transport: Windows named pipe `\\.\pipe\<endpoint>` (dev/tests on Linux: unix socket at the
`--endpoint` path). Framing: one JSON object per line (NDJSON, UTF-8, `\n`), max 1 MiB per line
from the client.

## Launch contract (front-end side)

1. Generate an unguessable endpoint name (GUID, 8-128 chars of `[A-Za-z0-9._-]`) and a random
   token of at least 32 characters.
2. Start `rschat_host.exe --endpoint=<name>` (extra args are forwarded to upstream's data-dir
   handling) with the token in the **environment variable** `RSCHAT_HOST_TOKEN`. Never put it
   on the command line.
3. Connect to the pipe (retry for a few seconds: the host creates it after it starts) and send
   `hello` as the very first line. The host serves one client and exits when it disconnects.

The host sends nothing before a valid `hello`; a wrong token, wrong protocol or a first line that
is not `hello` gets `{"type":"error","code":"unauthorized"}` and the host exits.

## Front-end -> host

| type | fields |
|---|---|
| `hello` | `token`, `protocol` (=1) |
| `ping` | |
| `request_qr` | |
| `refresh_threads` | |
| `send_message` | `to_id` (<=64 chars), `text` (non-empty, <=20000 chars), `is_group` |
| `open_thread` | `thread_id` (<=64 chars), `is_group`: send when a conversation is opened; the host reads the stored page and pages newer messages from the server |
| `sync_phone` / `resend_phone_sync` / `cancel_phone_sync` | ask the phone for recent personal and group messages (Sync V2/V1; the phone must confirm); resend restarts it; cancel stops it |
| `sync_groups` / `cancel_group_sync` | page group and Cloud history from the server into the local store |
| `save_media` | `thread_id`, `msg_id`: save the photo or video of that message into the downloads folder |
| `download_file` | `thread_id`, `msg_id`: download the file attached to that message |
| `load_older` | `thread_id`, `is_group`: "load more": shows 100 more messages of that conversation (held ones are re-sent at once, `source: "local"`) and reaches further back on the server |
| `shutdown` | |

Anything else is rejected. There is deliberately no way to reach upstream's updater.

## Host -> front-end

`ready` (`protocol`, `app_version`, `logged_in`, `uin`, `name`), `pong`, `error` (`code`),
`qr` (`png_base64`), `qr_scanned`, `qr_failed`, `login_success`, `login_failed`, `threads`
(`source`, `account`, `epoch`, `threads[]` with up to 50 newest messages each), `status`,
`message_sent`, `send_failed`, `history_failed` (`thread_id`: stored history could not be read), `file_saved` (`file_name`, `path`), `file_failed` (`error`), `sync_progress` (`kind` = phone|groups, `percent`, `status`), `sync_done` (`kind`, `added`, `cancelled`, `error`), `history_done` (`thread_id`, `completed`, `reached_start`: a history load for one conversation ended), `session_expired`, `session_unreachable`, `logged_out`, and
`unmapped` (`name` only) for upstream events that are not translated yet.

A `threads` event always carries the **merged** conversations it touched (the host folds every
upstream delivery into its own copy with upstream's `merge_thread_into`), each with `badge` (null = none, "" = dot, else the count), `pinned`, `muted`, `mention` and up to 100 (plus 100 per `load_older`) of the
newest messages in ascending time order. The front-end may therefore replace a conversation's
messages with what it receives. `source` says where the delivery came from (`threads`, `sync`,
`startup`, `live`, `history`, `local`, `phone_sync`).

Each message may carry `media` (`kind` photo|file|video, `thumb_url`, `url`, `file_name`, `width`,
`height`); for those, `text` is only the caption. Image URLs are https and already converted from
JPEG XL; saving never takes a URL from the front-end, only the ids of a message the host holds.

After `ready` the host does what upstream's own UI does at startup: `refresh_threads` when a
saved session exists, otherwise it requests a QR code.
