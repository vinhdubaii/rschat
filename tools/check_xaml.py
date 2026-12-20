#!/usr/bin/env python3
"""Keep WinUI XAML and its code-behind in step, without needing the .NET SDK.

A forgotten handler or x:Name only shows up as a compiler error on CI; this catches the common
cases locally:
  * every event handler named in a .xaml exists as a method in its .xaml.cs;
  * x:Class has a matching partial class in the code-behind;
  * every `local:Type` used in XAML is declared somewhere under app/;
  * code-behind does not use a lower-case element name (`foo.Text`, ...) that is neither an
    x:Name in the XAML nor declared in the C# file.
Exit status 1 when something is off.
"""
import pathlib
import re
import sys

APP = pathlib.Path(__file__).resolve().parent.parent / "app"
EVENTS = {
    "Click", "SelectionChanged", "KeyDown", "KeyUp", "PreviewKeyDown", "TextChanged", "Loaded",
    "Unloaded", "Tapped", "DoubleTapped", "RightTapped", "PointerPressed", "PointerReleased",
    "PointerEntered", "PointerExited", "ItemClick", "Checked", "Unchecked", "Toggled",
    "ValueChanged", "SizeChanged", "GotFocus", "LostFocus", "Opening", "Opened", "Closing",
    "Closed", "CloseButtonClick", "ActualThemeChanged",
}
PROPS = (
    "Visibility|Text|Source|IsOpen|IsActive|ItemsSource|SelectedItem|Severity|Message|Content|"
    "IsEnabled|Focus|ScrollIntoView|UpdateLayout|PlaceholderText"
)


def main():
    errors = []
    all_cs = {p: p.read_text(encoding="utf-8") for p in APP.rglob("*.cs") if "obj" not in p.parts}
    declared = "\n".join(all_cs.values())

    for xaml in sorted(APP.glob("*.xaml")):
        text = xaml.read_text(encoding="utf-8")
        cs_path = xaml.with_suffix(".xaml.cs")
        if not cs_path.exists():
            errors.append(f"{xaml.name}: no code-behind {cs_path.name}")
            continue
        cs = cs_path.read_text(encoding="utf-8")
        names = set(re.findall(r'x:Name="(\w+)"', text))

        for attr, value in re.findall(r'\b(\w+)="([A-Za-z_]\w*)"', text):
            if attr in EVENTS and not re.search(rf"\bvoid\s+{value}\s*\(", cs):
                errors.append(f"{xaml.name}: handler {attr}=\"{value}\" has no `void {value}(` in {cs_path.name}")

        m = re.search(r'x:Class="[\w.]*?(\w+)"', text)
        if m and not re.search(rf"partial\s+class\s+{m.group(1)}\b", cs):
            errors.append(f"{xaml.name}: x:Class {m.group(1)} has no partial class in {cs_path.name}")

        for tname in sorted(set(re.findall(r"\blocal:(\w+)", text))):
            if not re.search(rf"\b(class|record|struct|enum)\s+{tname}\b", declared):
                errors.append(f"{xaml.name}: local:{tname} is not declared in any .cs under app/")

        for ident, prop in re.findall(rf"\b([a-z][a-z0-9]*)\.({PROPS})\b", cs):
            if ident in names:
                continue
            if re.search(rf"\b(var|[A-Z]\w*(<[^>]*>)?\??)\s+{ident}\b", cs):
                continue  # a local, field or parameter
            errors.append(f"{cs_path.name}: `{ident}.{prop}` but there is no x:Name=\"{ident}\" in {xaml.name}")

        unused = sorted(n for n in names if not re.search(rf"\b{n}\b", cs))
        if unused:
            print(f"note: {xaml.name}: x:Name never used in code-behind: {', '.join(unused)}")

    for e in errors:
        print("error:", e)
    print("check_xaml:", "FAILED" if errors else "ok")
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main())
