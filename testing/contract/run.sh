#!/usr/bin/env bash
# Cross-language checks that need neither Windows nor an upstream build (Linux: uses unix sockets).
#   1. the Rust host's real message lines decode in the C# app code,
#   2. the C# app's commands are accepted by the Rust host parser,
#   3. the UI-free text helpers (search folding, links, day labels) behave,
#   4. HostClient launches/handshakes/stops a (fake) host process correctly.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
out="$(mktemp -d)"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

(cd "$here/../hostproto" && cargo run -q --example dump_host_msgs > "$out/host_msgs.ndjson")
(cd "$here" && dotnet run -- decode "$out")
(cd "$here/../hostproto" && cargo run -q --example check_client_cmds < "$out/client_cmds.ndjson" | tee "$out/rust_view.txt")
if grep -q '^FAIL' "$out/rust_view.txt"; then echo "Rust rejected a command the C# app sends" >&2; exit 1; fi
(cd "$here" && dotnet run -- text "$out")
(cd "$here" && dotnet run -- e2e "$out")
