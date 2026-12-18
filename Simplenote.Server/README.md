# Simplenote sync server

A self-hosted server for the Windows app's "Use your own server" option. It speaks the part of Simperium (the
service Simplenote syncs with) that the app uses, keeps every version of every note, and stores everything in one
SQLite file. It runs anywhere .NET 8 runs: Linux, Windows or macOS.

## Run it

```sh
dotnet publish Simplenote.Server -c Release -o out      # or: -r linux-x64 --self-contained for a machine without .NET
cd out
./simplenote-server adduser you@example.com             # asks for the password
./simplenote-server --Urls=http://localhost:5000
```

The app only uses plain http for a server on the same PC (`http://localhost:5000`). Anywhere else, put the server
behind a reverse proxy that serves https, for example Caddy:

```
notes.example.com {
    reverse_proxy localhost:5000
}
```

and set `"BehindProxy": true`, so the sign-in limit applies to each client rather than to the proxy. In the app,
enter `notes.example.com` as the server.

## Accounts

There's no admin page; manage accounts from the command line (stop the server first, or run it next to it: SQLite
handles both):

| Command | |
|---|---|
| `simplenote-server adduser <email>` | Creates an account (the password is read from the terminal, or one line of stdin) |
| `simplenote-server passwd <email>` | Changes the password and signs out every device |
| `simplenote-server deluser <email>` | Removes the account and all its notes |
| `simplenote-server users` | Lists the accounts |

## Settings

In `appsettings.json` next to the program, as `--Server:Name=value` arguments, or as `Server__Name` environment
variables:

| Setting | Default | |
|---|---|---|
| `DatabasePath` | `simplenote-server.db` | The SQLite file |
| `AppId` | (any) | The only app ID accepted; empty accepts any, keeping each app's notes apart |
| `ApiKey` | (any) | The API key the app must send when signing in (the app's "API key" field) |
| `AllowSignup` | `false` | Lets anyone create an account with `POST /1/{app}/create/` |
| `MaxObjectBytes` | 1 MB | Larger notes are refused (the app lists them as not synced) |
| `PathBase` | | When served under a path, such as `/simplenote` |
| `BehindProxy` | `false` | Trust the proxy's `X-Forwarded-For` / `X-Forwarded-Proto` |
| `SignInAttemptsPerMinute` | 10 | Per client address |

`Urls` (default `http://localhost:5000`) sets where it listens; use `http://0.0.0.0:5000` to listen on every
network interface.

## What it implements

- `POST /1/{app}/authorize/` with `{"username", "password"}` and `X-Simperium-API-Key`, answering
  `{"access_token", "username", "userid"}`. Passwords are stored as salted PBKDF2-SHA512 hashes, and tokens as
  SHA-256 hashes.
- The WebSocket at `/sock/1/{app}/websocket`, with one bucket per channel (`N:`):
  - `init`/`auth`;
  - `i` index pages;
  - `cv` (the changes since a change version, or `cv:?`);
  - `c` changes, as JSON diffs or full data, sent to every device of the account. Errors are 400, 404, 405 (wrong
    source version), 409 (duplicate), 412 (empty), 413 (too large) and 440 (bad diff);
  - `e` (a given version of an object);
  - `h` heartbeats.

  Changes in a bucket are applied one at a time, and a device only gets live changes once it has caught up, so it
  always sees them in order. Diffs are applied with the same code as the app (`Simplenote.Sync`).

`Simplenote.Server.Tests` runs the app's sync client against it: two devices editing, a new device reading the index,
catching up after being offline, conflicting offline edits, removals, too-large notes, separate accounts and sign-in
errors (`dotnet test Simplenote.Server.Tests`).
