#!/usr/bin/env python3
"""Stand-in for rschat_host: same launch contract (argv endpoint, token in env), tiny protocol."""
import json, os, socket, sys, time
mode = os.environ.get("FAKE_MODE", "ok")
ep = next(a.split("=", 1)[1] for a in sys.argv[1:] if a.startswith("--endpoint="))
dd = next(a.split("=", 1)[1] for a in sys.argv[1:] if a.startswith("--data-dir="))
tok = os.environ.get("RSCHAT_HOST_TOKEN", "")
assert "RSCHAT_HOST_TOKEN" not in " ".join(sys.argv), "token must not be on the command line"
if mode == "die":
    print("boom: cannot open data folder", file=sys.stderr); sys.exit(7)
path = f"/tmp/CoreFxPipe_{ep}"
if os.path.exists(path): os.remove(path)
srv = socket.socket(socket.AF_UNIX); srv.bind(path); os.chmod(path, 0o600); srv.listen(1)
import atexit
atexit.register(lambda: os.path.exists(path) and os.remove(path))
c, _ = srv.accept(); f = c.makefile("rwb", buffering=0)
def send(o): f.write((json.dumps(o, ensure_ascii=False) + "\n").encode())
hello = json.loads(f.readline())
if hello.get("type") != "hello" or hello.get("token") != tok or hello.get("protocol") != 1:
    send({"type": "error", "code": "unauthorized"}); sys.exit(2)
send({"type": "ready", "protocol": 1, "app_version": "fake", "logged_in": False, "uin": None, "name": dd})
send({"type": "qr", "png_base64": "AAAA"})
if mode == "die_after_ready":
    time.sleep(0.3); print("crashed later", file=sys.stderr); sys.exit(9)
for raw in f:
    m = json.loads(raw)
    if m["type"] == "ping": send({"type": "pong"})
    elif m["type"] == "send_message": send({"type": "message_sent", "thread_id": m["to_id"], "msg_id": "x1", "client_message_id": "", "text": m["text"]})
    elif m["type"] == "shutdown": break
os.remove(path)
