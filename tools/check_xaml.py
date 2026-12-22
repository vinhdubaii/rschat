#!/usr/bin/env python3
"""Keep WinUI XAML and its code-behind in step, without needing the .NET SDK.

A forgotten handler or x:Name only shows up as a compiler error on CI; this catches the common
cases locally:
  * every event handler named in a .xaml exists as a method in its .xaml.cs;
  * x:Class has a matching partial class in the code-behind;
  * every `local:Type` used in XAML is declared somewhere under app/;
  * every well-known UI/BCL type used in a .cs file has its namespace imported (a missing
    `using` is the most common reason the XAML compiler then "cannot resolve" our own types);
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
# Types we use that are NOT covered by ImplicitUsings, with the namespace that must be imported.
TYPE_NS = {
    "DataTemplateSelector": "Microsoft.UI.Xaml.Controls",
    "SelectionChangedEventArgs": "Microsoft.UI.Xaml.Controls",
    "InfoBar": "Microsoft.UI.Xaml.Controls",
    "InfoBarSeverity": "Microsoft.UI.Xaml.Controls",
    "KeyRoutedEventArgs": "Microsoft.UI.Xaml.Input",
    "BitmapImage": "Microsoft.UI.Xaml.Media.Imaging",
    "ImageSource": "Microsoft.UI.Xaml.Media",
    "DispatcherQueueTimer": "Microsoft.UI.Dispatching",
    "TextChangedEventArgs": "Microsoft.UI.Xaml.Controls",
    "TappedRoutedEventArgs": "Microsoft.UI.Xaml.Input",
    "TextBlock": "Microsoft.UI.Xaml.Controls",
    "Hyperlink": "Microsoft.UI.Xaml.Documents",
    "Run": "Microsoft.UI.Xaml.Documents",
    "DependencyProperty": "Microsoft.UI.Xaml",
    "DependencyPropertyChangedEventArgs": "Microsoft.UI.Xaml",
    "PropertyMetadata": "Microsoft.UI.Xaml",
    "FrameworkElement": "Microsoft.UI.Xaml",
    "DataPackage": "Windows.ApplicationModel.DataTransfer",
    "Clipboard": "Windows.ApplicationModel.DataTransfer",
    "CultureInfo": "System.Globalization",
    "CharUnicodeInfo": "System.Globalization",
    "UnicodeCategory": "System.Globalization",
    "StringBuilder": "System.Text",
    "NormalizationForm": "System.Text",
    "Regex": "System.Text.RegularExpressions",
    "RegexOptions": "System.Text.RegularExpressions",
    "Window": "Microsoft.UI.Xaml",
    "WindowEventArgs": "Microsoft.UI.Xaml",
    "Application": "Microsoft.UI.Xaml",
    "LaunchActivatedEventArgs": "Microsoft.UI.Xaml",
    "DataTemplate": "Microsoft.UI.Xaml",
    "DependencyObject": "Microsoft.UI.Xaml",
    "RoutedEventArgs": "Microsoft.UI.Xaml",
    "Visibility": "Microsoft.UI.Xaml",
    "FocusState": "Microsoft.UI.Xaml",
    "VirtualKey": "Windows.System",
    "DataWriter": "Windows.Storage.Streams",
    "InMemoryRandomAccessStream": "Windows.Storage.Streams",
    "ObservableCollection": "System.Collections.ObjectModel",
    "INotifyPropertyChanged": "System.ComponentModel",
    "PropertyChangedEventHandler": "System.ComponentModel",
    "PropertyChangedEventArgs": "System.ComponentModel",
    "CallerMemberName": "System.Runtime.CompilerServices",
    "ConcurrentQueue": "System.Collections.Concurrent",
    "Process": "System.Diagnostics",
    "ProcessStartInfo": "System.Diagnostics",
    "NamedPipeClientStream": "System.IO.Pipes",
    "PipeDirection": "System.IO.Pipes",
    "PipeOptions": "System.IO.Pipes",
    "RandomNumberGenerator": "System.Security.Cryptography",
    "UTF8Encoding": "System.Text",
    "JsonSerializer": "System.Text.Json",
    "JsonSerializerOptions": "System.Text.Json",
    "JsonNamingPolicy": "System.Text.Json",
    "JsonDocument": "System.Text.Json",
    "JsonException": "System.Text.Json",
}
PROPS = (
    "Visibility|Text|Source|IsOpen|IsActive|ItemsSource|SelectedItem|Severity|Message|Content|"
    "IsEnabled|Focus|ScrollIntoView|UpdateLayout|PlaceholderText"
)


def code_only(text):
    """Source with comments and string literals blanked, so words in them are not 'uses'."""
    text = re.sub(r"/\*.*?\*/", " ", text, flags=re.S)
    text = re.sub(r"//[^\n]*", " ", text)
    return re.sub(r'"(?:\\.|[^"\\\n])*"', '""', text)


# Names that exist in two imported namespaces at once; using either bare is error CS0104.
AMBIGUOUS = {
    ("Microsoft.UI.Dispatching", "Windows.System"): ["DispatcherQueue", "DispatcherQueueTimer", "DispatcherQueueHandler"],
}


def check_usings(path, text, errors):
    code = code_only(text)
    imported = set(re.findall(r"^\s*using\s+([\w.]+)\s*;", text, flags=re.M))
    for (ns_a, ns_b), names in AMBIGUOUS.items():
        if ns_a in imported and ns_b in imported:
            for n in names:
                # `DispatcherQueue.` is also the Window property, which wins over any type; only
                # the type names that cannot be properties are reported.
                if n != "DispatcherQueue" and re.search(rf"(?<![\w.]){n}\b", code):
                    errors.append(f"{path.name}: `{n}` is ambiguous between {ns_a} and {ns_b}; drop one using or qualify it")
    for tname, ns in TYPE_NS.items():
        if re.search(rf"(?<![\w.]){tname}\b", code) and ns not in imported:
            errors.append(f"{path.name}: uses {tname} but is missing `using {ns};`")


def main():
    errors = []
    all_cs = {p: p.read_text(encoding="utf-8") for p in APP.rglob("*.cs") if "obj" not in p.parts}
    declared = "\n".join(all_cs.values())
    for path, text in sorted(all_cs.items()):
        check_usings(path, text, errors)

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
