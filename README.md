# rschat

Mã nguồn của **RS Chat**: bộ patch + overlay dựng lõi **ctdozlite** (client Zalo viết bằng Rust, upstream
`ctdoteam1110/ctdozlite`) kèm giao diện **WinUI 3** thay cho giao diện egui gốc.
Repo này **không chứa mã nguồn upstream**: lúc build, CI kéo đúng bản đã ghim trong `UPSTREAM`.

## Cấu trúc

| Thư mục | Nội dung |
|---|---|
| `UPSTREAM` | tag + SHA upstream được ghim |
| `patches/` | patch cho file có sẵn của upstream (`git am`) |
| `overlay/` | file mới, chép đè vào cây upstream: shim `eframe`, module `headless`, host `rschat_host` |
| `tools/` | `setup-upstream.sh` (clone, kiểm SHA, áp patch, chép overlay, sinh code), `extract_items.py`, `gen_headless.py` |
| `testing/hostproto/` | test nhanh cho giao thức, không cần build upstream |
| `docs/protocol.md` | giao thức host <-> WinUI |

## Cách hoạt động

* `0001` gắn `src/headless/` làm `crate::gui`, nên mọi đường dẫn `crate::gui::...` của lõi vẫn chạy
  nhưng UI egui (~73k dòng) không được biên dịch.
* `overlay/shim/eframe` thay `eframe` bằng crate chỉ re-export `egui` (kiểu dữ liệu), nên winit/glow không bị build.
* Worker của upstream được gắn nguyên vẹn bằng `#[path]`; vài kiểu của UI mà nó cần (`GuiEvent`, `GuiTx`, ...)
  được `tools/gen_headless.py` trích nguyên văn lúc setup, tránh patch di chuyển code dễ xung đột.
* `0002` bỏ việc worker tự hỏi GitHub của upstream mỗi 30 phút; `0003` bỏ giao diện terminal.

## Dùng thử cục bộ

```bash
bash tools/setup-upstream.sh            # tạo ./.upstream (đã áp patch + overlay)
cd .upstream
cargo build --release --bin rschat_host --config "patch.crates-io.eframe.path='shim/eframe'"
```

Sửa patch: commit ngay trong `.upstream`, rồi `git format-patch` ra `patches/` (đừng sửa tay file `.patch`).
