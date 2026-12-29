---
name: build-and-publish
description: >-
  Build, publish to publish-small, and commit/push changes for DisplayRefreshRate.
  Use whenever compiling, verifying, deploying a new DisplayRefreshRate.exe build, or committing and pushing to GitHub.
---

# Build, Publish, and Push DisplayRefreshRate

Follow this workflow whenever building, deploying, or pushing changes for `DisplayRefreshRate`.

## 1. Sandboxed `.NET 8` Environment Setup

Always prefix `dotnet` invocations in PowerShell with writable CLI paths so the sandbox does not fail on `~/.dotnet/*.toolpath.sentinel`:

```powershell
$env:DOTNET_CLI_HOME = $env:TEMP
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
```

## 2. Fast Compile Verification (Offline / No Restore)

`DisplayRefreshRate.csproj` defaults to `<SelfContained>true</SelfContained>`, which fails offline with `NETSDK1112`. Override `SelfContained=false` for fast verification:

```powershell
$env:DOTNET_CLI_HOME = $env:TEMP; $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'; $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; dotnet build DisplayRefreshRate.csproj -c Release --no-restore -p:SelfContained=false
```

Verify `0 Warning(s)` and `0 Error(s)` before publishing.

## 3. Publish to `publish-small\`

Publish the framework-dependent single-file binary directly into `publish-small\` (preserving the user's `audio.ini` and shortcut):

```powershell
$env:DOTNET_CLI_HOME = $env:TEMP; $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'; $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; dotnet publish DisplayRefreshRate.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true --no-restore -o publish-small
```

### Handling Locked `DisplayRefreshRate.exe`
If `DisplayRefreshRate.exe` is running from `publish-small\`, `GenerateBundle` fails with `IOException: The process cannot access the file '...publish-small\DisplayRefreshRate.exe' because it is being used by another process`. The user permits closing the running app during rebuilds:
1. Close the running process (use `BypassSandbox: true` if host processes are not visible inside the sandbox):
   ```powershell
   Stop-Process -Name DisplayRefreshRate -Force -ErrorAction SilentlyContinue
   ```
2. Re-run the `dotnet publish` command above (add `--no-build` if the Release build already succeeded for an instant bundle write).
3. Remind the user to relaunch `publish-small\DisplayRefreshRate.exe` (or relaunch it if requested).

### Verification
Confirm the updated timestamp and size of `publish-small\DisplayRefreshRate.exe`:

```powershell
Get-Item publish-small\DisplayRefreshRate.exe | Select-Object FullName, Length, LastWriteTime
```

## 4. Commit and Push (`cs-display-tools`)

1. Inspect real content changes (filtering out `core.autocrlf` phantom diffs):
   ```powershell
   git status; git diff --stat
   ```
2. Stage only files with real changes and commit:
   ```powershell
   git add <files>; git commit -m "<message>"
   ```
3. Push to `origin/main` (try sandboxed first; if `ssh.exe` fails with `NtCreateDirectoryObject ... 0xC0000022`, retry `git push` with `BypassSandbox: true`):
   ```powershell
   git push
   ```
