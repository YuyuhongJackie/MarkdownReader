Markdown Reader

Run MarkdownReader.exe directly. The portable build does not write to the
Windows registry.

Requirements:
- Windows 10 or Windows 11 x64
- Microsoft Edge WebView2 Runtime
- For the lite build only: .NET 10 Desktop Runtime

The self-contained build already includes the .NET runtime. Both builds use
the system WebView2 Runtime to keep the package small. If WebView2 is missing,
install the Evergreen Runtime from Microsoft:
https://developer.microsoft.com/microsoft-edge/webview2/consumer/

User settings and browser profile data are stored in the data folder next to
the executable. If that folder is not writable, Markdown Reader falls back to
%LOCALAPPDATA%\MarkdownReader.

Keyboard shortcuts:
Ctrl+O             Open file
Ctrl+Shift+O       Open folder
Ctrl+N             New file
Ctrl+S             Save
Ctrl+Shift+S       Save as
Ctrl+F             Search current document
Ctrl+Shift+F       Search folder
Ctrl+E             Focus editor
Ctrl+1             Editor only
Ctrl+2             Split view
Ctrl+3             Preview
Ctrl+4             Reading view
Ctrl+B             Toggle browser
Ctrl++ / Ctrl+-    Zoom
Ctrl+0             Reset zoom
