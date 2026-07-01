# DCopy

DCopy is a small WinUI 3 tray tool for moving files or directories through plain clipboard text.

Drop one or more files/folders onto the window, and DCopy compresses them into `DCOPY2` text chunks. Copy the chunks to another machine or shell, then run the Linux extraction script to rebuild the original directory structure in the current directory.

## Features

- Drag files, folders, or mixed selections into a small always-on-top window.
- Compresses as tar + zstd, then encodes as plain text.
- Splits large payloads into ordered chunks; chunks carry their own id/index, so paste order does not matter.
- Adds `DCOPY_END` automatically for terminal paste mode.
- Tray icon supports show window, launch at sign-in, and exit.
- Starts hidden when launched normally or from sign-in.
- Optional "Git changes only" mode: walks upward to the Git root and includes only modified, staged, and untracked files under the selected path.
- Linux extractor reads clipboard automatically when possible and falls back to hidden terminal paste.

## Windows App

Requirements:

- Windows 10 1809 or later.
- .NET 8 SDK for building.
- Visual Studio with WinUI 3 / Windows App SDK workload for development.

Build:

```powershell
dotnet build C:\Workspace\script\directory-copy\directory-copy.csproj -p:Platform=x64
```

Run from the unpackaged Debug output:

```powershell
C:\Workspace\script\directory-copy\bin\x64\Debug\net8.0-windows10.0.19041.0\win-x64\DCopy.exe
```

## Installer

The packaging script publishes a self-contained Windows build and compiles an Inno Setup installer.

```powershell
powershell -ExecutionPolicy Bypass -File C:\Workspace\script\directory-copy\installer\build-installer.ps1
```

Install Inno Setup 6 first:

```powershell
winget install --id JRSoftware.InnoSetup -e --source winget
```

If `ISCC.exe` is not on `PATH`, set `ISCC_PATH` before building:

```powershell
$env:ISCC_PATH = 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe'
powershell -ExecutionPolicy Bypass -File C:\Workspace\script\directory-copy\installer\build-installer.ps1
```

The installer uses per-user installation:

```text
%LOCALAPPDATA%\Programs\DCopy
```

Launch at sign-in is controlled by the tray icon menu. The uninstaller removes both the current `DCopy` and older `DirectoryCopy` startup registry entries.

## Linux Extraction

Copy `dcopy-extract.sh` to your Linux machine, then run it in the destination directory:

```bash
bash "$HOME/Scripts/dcopy-extract.sh"
```

For a shell function:

```bash
dcopy_extract() {
  bash "$HOME/Scripts/dcopy-extract.sh"
}
```

The script tries clipboard readers in this order when available: `wl-paste`, `xclip`, `xsel`, `pbpaste`, `termux-clipboard-get`, `win32yank.exe`, `clipboard`, `cb`, and `powershell.exe Get-Clipboard`. If none are available, it asks for a paste with terminal echo disabled and stops at `DCOPY_END`.

The extractor validates chunk length, chunk hash, archive hash, and unsafe tar paths before extracting. It preserves directory structure but not file permissions.

## Notes

- Git mode requires `git` in `PATH`.
- DCopy is intended for trusted text payloads. The extractor rejects absolute paths and parent-directory traversal, but you should still treat incoming archive text as executable-level trust.
- The `DCOPY2` text format is project-specific and may evolve before a stable 1.0 release.
