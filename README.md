# FluentNote

FluentNote is a native Windows client for [Simplenote](https://simplenote.com), built with WinUI 3 (Windows App SDK).
It syncs with Simplenote's servers, or with a self-hosted server ([Simplenote.Server](Simplenote.Server/README.md)),
and keeps notes on the PC so they work offline.

FluentNote is made independently: it isn't made or endorsed by Automattic, the makers of Simplenote. It's licensed under
the [GNU AGPL 3.0](LICENSE.txt); see also its [privacy statement](#privacy) and the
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

FluentNote is a Windows client for Simplenote, made independently: it isn't made or endorsed by Automattic, the makers
of Simplenote. FluentNote has no servers of its own, and collects nothing about you: no analytics, no tracking, no ads.

### Your account and notes

FluentNote signs in to Simplenote with the account you give it and syncs your notes, tags and account settings with
Simplenote's servers, as Simplenote's own apps do. What Simplenote does with them is covered by
[Simplenote's terms](https://simplenote.com/terms/) and [Automattic's privacy policy](https://automattic.com/privacy/).

If you sign in to a server of your own instead, your notes go only to that server.

### What stays on this PC

- Your notes, tags and their earlier versions, so they work offline (in the app's local data folder).
- The sign-in token, in Windows' Credential Manager. Your password isn't kept.
- Your settings.
- If you add FluentNote's widgets to the Widgets Board, the notes they show, which Windows keeps to draw them.
- `crash.log`, describing what went wrong when the app crashed.

Logging out removes the notes, tags and token from this PC.

### When FluentNote contacts anything else

- **Crash reports** are never sent on their own. After a crash, FluentNote shows what went wrong and lets you report it
  on GitHub or copy it. The report holds versions and where in the app it happened, with anything quoted, email
  addresses and your user name left out. Reporting it on GitHub falls under
  [GitHub's privacy statement](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement).
- **Images in Markdown notes** are loaded from the websites they're on when the note is previewed, as a browser would.
- **Writing tools** run an AI model on this PC with Microsoft's Foundry Local: the text you use them on never leaves
  it. The list of models and the models you download come from Microsoft, and Foundry Local may send Microsoft a
  minimal event saying it's running (FluentNote turns off the rest of its telemetry). Models downloaded in FluentNote
  are kept in its folder; models installed with Foundry Local's own `foundry` command are only read.
- **Links** you follow, Change password, Delete account and verifying your email open in your browser.

### Questions

Ask in the project's [issues](https://github.com/francescomazzella/fluentnote/issues).
