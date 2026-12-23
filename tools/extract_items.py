#!/usr/bin/env python3
"""Extract named top-level Rust items (with their attributes/docs and impl blocks) from a file.

Why this exists: the headless build needs a handful of types that upstream defines inside the
egui front-end file (`GuiEvent`, `GuiTx`, ...). A patch that moves them would conflict on almost
every upstream release, so we copy them verbatim at setup time instead.

Usage: extract_items.py SRC OUT NAME [NAME ...]
Exit status 1 if any requested name was not found (so CI fails loudly after an upstream change).
"""
import re
import sys

KINDS = ("fn", "struct", "enum", "const", "static", "type", "trait", "union", "impl", "macro_rules")
HEAD_RE = re.compile(
    r"^(?:pub(?:\s*\([^)]*\))?\s+)?(?:default\s+)?(?:async\s+)?(?:const\s+)?(?:unsafe\s+)?(?:extern\s+\"[^\"]*\"\s+)?"
    r"(fn|struct|enum|const|static|type|trait|union|impl|macro_rules!)\b\s*(?:mut\s+)?([A-Za-z_][A-Za-z0-9_]*)?"
)
# The invariants checker counts every `allow`, so a copied one would count twice.
ALLOW_RE = re.compile(r"^[ \t]*#\[allow\([^\]]*\)\][ \t]*\r?\n", re.M)


def split_top_level(src):
    """Return [(start, end)] spans of top-level items, using a small Rust-aware scanner."""
    spans = []
    n = len(src)
    i = 0
    start = 0
    depth = 0
    while i < n:
        c = src[i]
        two = src[i:i + 2]
        if two == "//":
            j = src.find("\n", i)
            i = n if j < 0 else j
            continue
        if two == "/*":
            level = 1
            i += 2
            while i < n and level:
                if src[i:i + 2] == "/*":
                    level += 1
                    i += 2
                elif src[i:i + 2] == "*/":
                    level -= 1
                    i += 2
                else:
                    i += 1
            continue
        # raw strings: r"..", r#".."#, br#".."#
        m = re.match(r'b?r(#*)"', src[i:i + 12]) if c in "rb" and (i == 0 or not (src[i - 1].isalnum() or src[i - 1] == "_")) else None
        if m:
            hashes = m.group(1)
            end_tok = '"' + hashes
            j = src.find(end_tok, i + m.end())
            i = n if j < 0 else j + len(end_tok)
            continue
        if c == '"':
            i += 1
            while i < n and src[i] != '"':
                i += 2 if src[i] == "\\" else 1
            i += 1
            continue
        if c == "'":
            if src[i + 1:i + 2] == "\\":
                j = src.find("'", i + 2)
                i = j + 1 if j > 0 else i + 1
            elif src[i + 2:i + 3] == "'":
                i += 3
            else:
                i += 1  # lifetime
            continue
        if c in "({[":
            depth += 1
        elif c in ")}]":
            depth -= 1
            if depth == 0 and c == "}":
                k = i + 1
                while k < n and src[k] in " \t\r\n":
                    k += 1
                if k < n and src[k] == ";":
                    i = k  # fall through to the `;` handler below
                    c = ";"
                else:
                    spans.append((start, i + 1))
                    start = i + 1
                    i += 1
                    continue
        if c == ";" and depth == 0:
            spans.append((start, i + 1))
            start = i + 1
        i += 1
    return spans


def strip_leading(text):
    """Drop leading whitespace, comments and attributes; return the remaining item text."""
    i, n = 0, len(text)
    while i < n:
        if text[i] in " \t\r\n":
            i += 1
        elif text.startswith("//", i):
            j = text.find("\n", i)
            i = n if j < 0 else j
        elif text.startswith("/*", i):
            j = text.find("*/", i)
            i = n if j < 0 else j + 2
        elif text.startswith("#[", i) or text.startswith("#![", i):
            depth = 0
            while i < n:
                if text[i] == "[":
                    depth += 1
                elif text[i] == "]":
                    depth -= 1
                    if depth == 0:
                        i += 1
                        break
                elif text[i] == '"':
                    i += 1
                    while i < n and text[i] != '"':
                        i += 2 if text[i] == "\\" else 1
                i += 1
        else:
            break
    return text[i:]


def impl_target(head):
    """Name of the type an `impl` block is for."""
    head = head.split("{", 1)[0]
    head = re.sub(r"\bwhere\b.*", "", head, flags=re.S)
    rest = head[len("impl"):].lstrip()
    if rest.startswith("<"):  # skip generic parameter list
        depth = 0
        for k, ch in enumerate(rest):
            depth += ch == "<"
            depth -= ch == ">"
            if depth == 0:
                rest = rest[k + 1:]
                break
    if " for " in rest:
        rest = rest.split(" for ", 1)[1]
    m = re.match(r"[\s&]*(?:[A-Za-z_]\w*::)*([A-Za-z_]\w*)", rest)
    return m.group(1) if m else None


def items(src):
    for s, e in split_top_level(src):
        text = src[s:e]
        body = strip_leading(text)
        m = HEAD_RE.match(body)
        if not m:
            continue
        kind, name = m.group(1), m.group(2)
        if kind == "impl":
            name = impl_target(body)
        yield kind, name, text


def main(argv):
    if len(argv) < 4:
        print(__doc__)
        return 2
    src_path, out_path, wanted = argv[1], argv[2], set(argv[3:])
    src = open(src_path, encoding="utf-8").read()
    found, out = set(), []
    for kind, name, text in items(src):
        if name in wanted:
            found.add(name)
            out.append(ALLOW_RE.sub("", text).strip("\n") + "\n")
    missing = wanted - found
    with open(out_path, "w", encoding="utf-8") as f:
        f.write("\n".join(out))
    if missing:
        print(f"extract_items: not found in {src_path}: {sorted(missing)}", file=sys.stderr)
        return 1
    print(f"extract_items: {len(out)} items -> {out_path}")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
