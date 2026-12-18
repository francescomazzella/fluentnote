# FluentNote

FluentNote is a native Windows client for [Simplenote](https://simplenote.com), built with WinUI 3 (Windows App SDK).
It syncs with Simplenote's servers, or with a self-hosted server ([Simplenote.Server](Simplenote.Server/README.md)),
and keeps notes on the PC so they work offline.

FluentNote is made independently: it isn't made or endorsed by Automattic, the makers of Simplenote. It's licensed under
the [GNU AGPL 3.0](LICENSE.txt); see also its [privacy statement](https://francescomazzella.github.io/fluentnote/privacy) and the
[third-party notices](THIRD-PARTY-NOTICES.txt).

## Install

FluentNote is on its way to the Microsoft Store. Until it's there, build it from the source as described below.

## Icon

The icon is [branding/fluentnote.svg](branding/fluentnote.svg). After changing it, `pwsh branding/make-assets.ps1`
draws the app's images in `Simplenote.WinUI/Assets` again (with Microsoft Edge).

## Build and run

You need Windows 10 1809 or later, the .NET 8 SDK (or newer), and Visual Studio 2022 with the "WinUI application
development" workload for running the app.

- **Run:** open `simplenote-windows.slnx` in Visual Studio, pick `Simplenote.WinUI` and the `x64` platform, and run.
  The app is packaged (MSIX), so Visual Studio deploys it before starting it.
- **Build from the command line:** `dotnet build simplenote-windows.slnx -p:Platform=x64`. Warnings are errors, and
  the code style rules in `.editorconfig` are checked during the build.

## Tests

```sh
dotnet test Simplenote.Core.Tests     # merging, search, editing, find and replace, history, dates, preview HTML, import
dotnet test Simplenote.Sync.Tests     # JSON diff (against node-simperium's), protocol, connection, storage
dotnet test Simplenote.Server.Tests   # the app's sync client against the server, end to end
```

They run on any OS with the .NET 8 SDK; the WinUI app itself has no automated tests yet.

## Projects

| Project | |
|---|---|
| `Simplenote.WinUI` | The app |
| `Simplenote.Core` | The app's logic that doesn't need Windows: note models, merging, search, list editing, find and replace, history |
| `Simplenote.Sync` | Sign-in and the Simperium sync protocol: client, JSON diffs, local storage of what the server has |
| `Simplenote.MarkdownTextBlock` | The native Markdown preview (from the Windows Community Toolkit Labs, MIT) |
| `Simplenote.Server` | A self-hosted sync server that runs on Linux, Windows or macOS ([README](Simplenote.Server/README.md)) |
| `*.Tests` | The tests above |

## Privacy

FluentNote collects nothing about you. The [privacy statement](https://francescomazzella.github.io/fluentnote/privacy) says what it keeps on your PC and
what it contacts. It's [docs/privacy.html](docs/privacy.html), published with GitHub Pages.
