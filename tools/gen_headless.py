#!/usr/bin/env python3
"""Generate the verbatim copies of upstream items that the headless `gui` stand-in needs.

Run from tools/setup-upstream.sh after the patches and overlay are in place.
Usage: gen_headless.py UPSTREAM_DIR
"""
import os
import re
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))

# (source file, generated file, item names). Keep the lists minimal: every name here is a
# place where an upstream refactor can break the build, which is exactly what CI should tell us.
SPEC = [
    (
        "src/gui.rs",
        "src/headless/extracted_gui.rs",
        [
            "GuiEvent", "GuiTx", "UpdateCheckResult", "BackupOperation", "BackupMediaScope",
            "BackupImageError", "LocalHistoryRequest",
        ],
    ),
    (
        "src/gui/messages.rs",
        "src/headless/extracted_messages.rs",
        ["FolderPick", "PickPurpose", "finalize_clipboard_rgba_image", "normalize_ts_ms"],
    ),
    (
        "src/gui/stickers.rs",
        "src/headless/extracted_stickers.rs",
        ["get_ami_fat_cat_gif", "AMI_FAT_CAT_CATE_ID", "AMI_FAT_CAT_ITEMS"],
    ),
]


def gen_variant_names(root):
    """Write `GuiEvent::variant_name()`, so unmapped events can be reported by name only."""
    sys.path.insert(0, HERE)
    import extract_items

    src = open(os.path.join(root, "src/headless/extracted_gui.rs"), encoding="utf-8").read()
    text = next(t for k, n, t in extract_items.items(src) if k == "enum" and n == "GuiEvent")
    body = text[text.index("{") + 1: text.rindex("}")]
    body = "\n".join(l for l in body.split("\n") if not l.lstrip().startswith("//"))
    variants, cur, depth = [], [], 0
    for ch in body:
        if ch in "({[":
            depth += 1
        elif ch in ")}]":
            depth -= 1
        if ch == "," and depth == 0:
            variants.append("".join(cur))
            cur = []
        else:
            cur.append(ch)
    variants.append("".join(cur))
    arms = []
    for v in variants:
        v = v.strip()
        if not v:
            continue
        attrs = [l.strip() for l in v.split("\n") if l.strip().startswith("#[")]
        rest = "\n".join(l for l in v.split("\n") if not l.strip().startswith("#[")).strip()
        m = re.match(r"([A-Za-z_]\w*)\s*([({])?", rest)
        if not m:
            sys.exit(f"gen_variant_names: cannot parse variant: {v[:60]!r}")
        name, opener = m.group(1), m.group(2)
        pat = {"(": "(..)", "{": " { .. }", None: ""}[opener]
        arms.append("".join(a + "\n            " for a in attrs) + f'GuiEvent::{name}{pat} => "{name}",')
    out = os.path.join(root, "src/headless/extracted_variant_names.rs")
    with open(out, "w", encoding="utf-8") as f:
        f.write("impl GuiEvent {\n    pub(crate) fn variant_name(&self) -> &'static str {\n        match self {\n")
        for a in arms:
            f.write("            " + a + "\n")
        f.write("        }\n    }\n}\n")
    print(f"gen_variant_names: {len(arms)} variants -> {out}")


def main():
    root = sys.argv[1]
    for src, out, names in SPEC:
        rc = subprocess.call(
            [sys.executable, os.path.join(HERE, "extract_items.py"),
             os.path.join(root, src), os.path.join(root, out), *names]
        )
        if rc:
            sys.exit(rc)
    gen_variant_names(root)


if __name__ == "__main__":
    main()
