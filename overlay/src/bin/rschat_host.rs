#![cfg_attr(windows, windows_subsystem = "windows")]
//! rschat host: runs upstream's session worker without any UI and talks to the WinUI
//! front-end over a private local endpoint (named pipe on Windows, unix socket elsewhere, the
//! latter only for development and tests).
//!
//! Security model: the endpoint name is unguessable, the pipe is created with
//! `first_pipe_instance` (no squatting) and `reject_remote_clients`, nothing is sent before the
//! client proves it knows the launch token (passed through the environment, never argv), and only
//! commands listed in `proto::ClientMsg` can reach the worker. The host serves exactly one
//! client and exits when it disconnects, so the front-end owns its lifetime.

use std::io;
use std::path::Path;
use std::time::Duration;

use anyhow::{bail, Context, Result};
use tokio::io::{AsyncBufReadExt, AsyncRead, AsyncReadExt, AsyncWrite, AsyncWriteExt, BufReader};
use tokio::sync::mpsc;

use zalo_rust::gui::host_api;
use zalo_rust::gui::host_state::{self, Shared};
use zalo_rust::gui::proto::{
    parse_client_line, token_matches, ClientMsg, HostMsg, ProtoError, MAX_LINE_BYTES, PROTOCOL,
};
use zalo_rust::gui::{map_event, widen_view, WorkerCmd};
use zalo_rust::session::Session;
use zalo_rust::{account_manager, data_dir, logger, single_instance};

const TOKEN_ENV: &str = "RSCHAT_HOST_TOKEN";
const MIN_TOKEN_LEN: usize = 32;
const CONNECT_TIMEOUT: Duration = Duration::from_secs(30);
const HELLO_TIMEOUT: Duration = Duration::from_secs(10);

trait Stream: AsyncRead + AsyncWrite + Unpin + Send {}
impl<T: AsyncRead + AsyncWrite + Unpin + Send> Stream for T {}
type BoxStream = Box<dyn Stream>;

#[cfg(unix)]
async fn accept_client(endpoint: &str) -> io::Result<BoxStream> {
    use std::os::unix::fs::PermissionsExt;
    let _ = std::fs::remove_file(endpoint);
    let listener = tokio::net::UnixListener::bind(endpoint)?;
    std::fs::set_permissions(endpoint, std::fs::Permissions::from_mode(0o600))?;
    let (stream, _) = listener.accept().await?;
    Ok(Box::new(stream))
}

#[cfg(windows)]
async fn accept_client(endpoint: &str) -> io::Result<BoxStream> {
    use tokio::net::windows::named_pipe::ServerOptions;
    let server = ServerOptions::new()
        .first_pipe_instance(true)
        .reject_remote_clients(true)
        .create(format!(r"\\.\pipe\{endpoint}"))?;
    server.connect().await?;
    Ok(Box::new(server))
}

/// Read NDJSON lines with a hard size cap and forward them parsed. A cancel-safe design: this
/// runs in its own task so the main loop can `select!` on channels instead of partial reads.
async fn read_lines<R: AsyncRead + Unpin>(
    mut rd: BufReader<R>,
    tx: mpsc::UnboundedSender<Result<ClientMsg, ProtoError>>,
) {
    let mut buf = Vec::new();
    loop {
        buf.clear();
        let n = match (&mut rd)
            .take(MAX_LINE_BYTES as u64 + 1)
            .read_until(b'\n', &mut buf)
            .await
        {
            Ok(n) => n,
            Err(_) => break,
        };
        if n == 0 {
            break;
        }
        if buf.len() > MAX_LINE_BYTES && !buf.ends_with(b"\n") {
            // Cannot resynchronise inside an oversized line: report and stop reading.
            let _ = tx.send(Err(ProtoError::TooLong));
            break;
        }
        if tx.send(parse_client_line(&buf)).is_err() {
            break;
        }
    }
}

async fn write_msg<W: AsyncWrite + Unpin>(wr: &mut W, msg: &HostMsg) -> io::Result<()> {
    wr.write_all(msg.to_line().as_bytes()).await?;
    wr.flush().await
}

/// What the front-end learns about the restored session in `ready`.
struct Startup {
    logged_in: bool,
    uin: Option<String>,
    name: Option<String>,
}

async fn serve(stream: BoxStream, token: String, session: Session, startup: Startup) -> Result<()> {
    let (rd, mut wr) = tokio::io::split(stream);
    let (cmd_tx, mut cmd_rx) = mpsc::unbounded_channel();
    tokio::spawn(read_lines(BufReader::new(rd), cmd_tx));

    // Handshake first; the worker (and so every event) only starts after it succeeds.
    let authed = match tokio::time::timeout(HELLO_TIMEOUT, cmd_rx.recv()).await {
        Ok(Some(Ok(ClientMsg::Hello { token: got, protocol }))) => {
            protocol == PROTOCOL && token_matches(&token, &got)
        }
        _ => false,
    };
    if !authed {
        let _ = write_msg(&mut wr, &HostMsg::Error { code: "unauthorized".into() }).await;
        bail!("handshake rejected");
    }
    write_msg(
        &mut wr,
        &HostMsg::Ready {
            protocol: PROTOCOL,
            app_version: env!("CARGO_PKG_VERSION").to_string(),
            logged_in: startup.logged_in,
            uin: startup.uin.clone(),
            name: startup.name.clone(),
        },
    )
    .await?;

    // The conversation mirror lives here: the pump thread merges events into it and the command
    // handler reads it (for paging history), so both share one handle.
    let state = host_state::new_shared(startup.uin.as_deref().unwrap_or(""));
    let events = host_api::start(session);
    let (ev_tx, mut ev_rx) = mpsc::unbounded_channel();
    let pump_state = state.clone();
    std::thread::Builder::new()
        .name("host-events".into())
        .spawn(move || {
            while let Ok(ev) = events.recv() {
                for msg in map_event(&pump_state, ev) {
                    if ev_tx.send(msg).is_err() {
                        return;
                    }
                }
            }
        })
        .context("cannot start the event pump")?;

    // Same first move as upstream's own UI: refresh when logged in, otherwise offer a QR.
    host_api::send(if startup.logged_in { WorkerCmd::RefreshThreads } else { WorkerCmd::RequestQr });

    loop {
        tokio::select! {
            cmd = cmd_rx.recv() => match cmd {
                None => break,
                Some(Err(e)) => {
                    write_msg(&mut wr, &HostMsg::Error { code: e.code().into() }).await?;
                }
                Some(Ok(msg)) => {
                    if !handle(msg, &mut wr, &state).await? {
                        break;
                    }
                }
            },
            ev = ev_rx.recv() => match ev {
                Some(msg) => write_msg(&mut wr, &msg).await?,
                None => break,
            },
        }
    }
    Ok(())
}

/// Returns `Ok(false)` when the front-end asked the host to stop.
async fn handle<W: AsyncWrite + Unpin>(msg: ClientMsg, wr: &mut W, state: &Shared) -> Result<bool> {
    let cmd = match msg {
        ClientMsg::Hello { .. } => {
            write_msg(wr, &HostMsg::Error { code: "already_authenticated".into() }).await?;
            return Ok(true);
        }
        ClientMsg::Ping => {
            write_msg(wr, &HostMsg::Pong).await?;
            return Ok(true);
        }
        ClientMsg::Shutdown => return Ok(false),
        ClientMsg::RequestQr => WorkerCmd::RequestQr,
        ClientMsg::RefreshThreads => WorkerCmd::RefreshThreads,
        ClientMsg::SendMessage { to_id, text, is_group } => {
            WorkerCmd::SendMessage { to_id, text, is_group }
        }
        ClientMsg::OpenThread { thread_id, is_group } => {
            return reply_if_unavailable(host_api::open_thread(state, &thread_id, is_group, false), wr).await;
        }
        ClientMsg::SaveMedia { thread_id, msg_id } => {
            return reply_result(host_api::save_media(state, &thread_id, &msg_id), wr).await;
        }
        ClientMsg::DownloadFile { thread_id, msg_id } => {
            return reply_result(host_api::download_file(state, &thread_id, &msg_id), wr).await;
        }
        ClientMsg::SyncPhone => return reply_result(host_api::sync_phone(state, false), wr).await,
        ClientMsg::ResendPhoneSync => return reply_result(host_api::sync_phone(state, true), wr).await,
        ClientMsg::SyncGroups => return reply_result(host_api::sync_groups(state), wr).await,
        ClientMsg::CancelPhoneSync => {
            host_api::cancel_phone_sync();
            return Ok(true);
        }
        ClientMsg::CancelGroupSync => {
            host_api::cancel_group_sync();
            return Ok(true);
        }
        ClientMsg::LoadOlder { thread_id, is_group } => {
            if let Some(msg) = widen_view(state, &thread_id) {
                write_msg(wr, &msg).await?;
            }
            return reply_if_unavailable(host_api::open_thread(state, &thread_id, is_group, true), wr).await;
        }
    };
    if !host_api::send(cmd) {
        write_msg(wr, &HostMsg::Error { code: "worker_unavailable".into() }).await?;
    }
    Ok(true)
}

async fn reply_result<W: AsyncWrite + Unpin>(res: Result<(), &'static str>, wr: &mut W) -> Result<bool> {
    if let Err(code) = res {
        write_msg(wr, &HostMsg::Error { code: code.into() }).await?;
    }
    Ok(true)
}

async fn reply_if_unavailable<W: AsyncWrite + Unpin>(sent: bool, wr: &mut W) -> Result<bool> {
    if !sent {
        write_msg(wr, &HostMsg::Error { code: "worker_unavailable".into() }).await?;
    }
    Ok(true)
}

fn valid_endpoint(name: &str) -> bool {
    if cfg!(windows) {
        (8..=128).contains(&name.len())
            && name.chars().all(|c| c.is_ascii_alphanumeric() || matches!(c, '-' | '_' | '.'))
    } else {
        !name.is_empty()
    }
}

fn run() -> Result<()> {
    let args: Vec<String> = std::env::args().skip(1).collect();
    if args.iter().any(|a| a == "--version") {
        println!("rschat-host {} (protocol {PROTOCOL})", env!("CARGO_PKG_VERSION"));
        return Ok(());
    }
    let endpoint = args
        .iter()
        .find_map(|a| a.strip_prefix("--endpoint="))
        .map(str::to_string)
        .context("missing --endpoint=NAME")?;
    if !valid_endpoint(&endpoint) {
        bail!("invalid --endpoint");
    }
    let token = std::env::var(TOKEN_ENV).with_context(|| format!("missing {TOKEN_ENV}"))?;
    std::env::remove_var(TOKEN_ENV);
    if token.len() < MIN_TOKEN_LEN {
        bail!("{TOKEN_ENV} is too short");
    }

    // Also moves the working directory into the data folder: session.json is relative to it.
    data_dir::initialize(&args)?;
    logger::init(false);

    // One host per data folder, exactly like upstream's own launcher.
    let _instance = match single_instance::acquire(Path::new(".")) {
        Ok(single_instance::Acquired::Primary(guard)) => Some(guard),
        Ok(single_instance::Acquired::AlreadyRunning) => {
            bail!("another RS Chat or ctdozlite instance already uses this data folder")
        }
        // Fail open like upstream: a broken lock file must not stop the app from starting.
        Err(err) => {
            logger::log_error("host::single_instance", &err.to_string());
            None
        }
    };

    let mut session = Session::new(false, false, false)?;
    if Path::new("session.json").exists() {
        let _ = session.load_from_file("session.json");
    }
    let logged_in = session.login.is_some() && !session.is_expired_marked();
    let uin = session.login.as_ref().map(|l| l.uin.clone());
    let name = session.login.as_ref().map(|l| l.display_name.clone());
    account_manager::set_active_uin(uin.as_deref().unwrap_or(""));
    let startup = Startup { logged_in, uin, name };

    tokio::runtime::Builder::new_current_thread()
        .enable_all()
        .build()?
        .block_on(async move {
            let stream = tokio::time::timeout(CONNECT_TIMEOUT, accept_client(&endpoint))
                .await
                .context("no front-end connected in time")??;
            serve(stream, token, session, startup).await
        })
}

fn main() {
    if let Err(err) = run() {
        eprintln!("rschat-host: {err:#}");
        std::process::exit(1);
    }
}
