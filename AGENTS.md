<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation -->

# Working on Plan B Windows

Plan B Windows is a per-user WPF desktop companion for Windows x64. It adds
monitor-aware menu bars, taskbars, Programs categories, Quick Launch pins,
Stacks folder browsing, search and a system tray. **Explorer owns the desktop.**
Keep it running. Never change the Windows shell registry, terminate Explorer
or enable startup as part of a routine development cycle.

## Start here

- The canonical repository is [LuganoPlanB/windows](https://github.com/LuganoPlanB/windows).
  Older clones may have a redirected origin called `plan-b-windows`.
  Run `git rev-parse --show-toplevel`, `git status -sb`, `git remote -v` and
  `git log -1 --oneline`. A parent workspace can contain several checkouts.
- Preserve local edits and the requested branch. For the latest baseline in
  a clean checkout use `git switch master` then `git pull --ff-only origin master`.
  For a PR, fetch and fast-forward its actual head branch instead. Check the SHA
  on every machine. Use a separate checkout if the histories diverge.
- Run the PowerShell examples from the folder containing `build.ps1` and
  `global.json`. Quote paths containing spaces. The solution is
  `PlanB Desktop/PlanB Desktop.sln`. The app project is one level deeper.
- **Quick restart** in an interactive PowerShell 7 session on Windows
  with the installed copy closed uses `& './PlanB Desktop/Restart-Debug.ps1'`.
  For TOML edits, validate and use live reload instead. For CI parity start
  with `./build.ps1 -Target Verify`. See [the docs index](docs/README.md).

## Provision a Windows development machine

Use Windows 11 AMD64, Git, x64 PowerShell 7 (`pwsh`) and the stable x64 .NET
SDK selected by [global.json](global.json). With WinGet, install missing
prerequisites from a Windows terminal. Run only the lines the machine needs.

```powershell
winget install --exact --id Git.Git
winget install --exact --id Microsoft.PowerShell
winget install --exact --id Microsoft.DotNet.SDK.10 --architecture x64
winget install --exact --id Microsoft.VCRedist.2015+.x64
```

Open a **new** x64 `pwsh` so PATH is current. For a fresh clone use
`git clone https://github.com/LuganoPlanB/windows.git windows` then `Set-Location windows`.

```powershell
git --version
$PSVersionTable.PSVersion
[System.Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture
dotnet --list-sdks
dotnet --version
dotnet --list-runtimes | Select-String Microsoft.WindowsDesktop.App
```

- Check `dotnet --version` **inside the checkout**. The current pin is
  10.0.401 with latestPatch, so use a stable 10.0.4xx SDK at or above that
  patch. A runtime alone or another feature band will not satisfy it. If
  WinGet selects a different band, install the matching [Windows x64 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)
  side by side. Debug uses the Windows Desktop runtime. Visual Studio with
  .NET desktop development is optional for F5 and Hot Reload.
- [Directory.Build.props](Directory.Build.props) enforces `net10.0-windows`,
  `x64`, `win-x64` and locked restore. [Directory.Packages.props](Directory.Packages.props)
  centralizes versions including ManagedShell, Microsoft.Extensions hosting,
  Tomlyn, Nerdbank.GitVersioning, xUnit and Coverlet. Use a Git checkout with
  history. NuGet restores managed dependencies. Test and Verify also restore
  ReportGenerator from `.config/dotnet-tools.json`.
- Windows builds use `pwsh` to fetch the pinned libffssw release from GitHub
  and check archive and file hashes. See `scripts/Get-Libffssw.ps1` and
  `scripts/Libffssw.psd1`. The [x64 VC++ runtime](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist)
  is needed to load `ffssw.dll` for search. Check PATH, network access to NuGet
  and GitHub release assets, proxy settings and hashes on failure. Keep the
  checks intact. Keep private feed configuration outside the repo and artifacts.
  `PLANB_TOOL_NUGET_CONFIG` selects a NuGet config for tool restore.
- For dependency changes update the central version and affected references.
  Only for a deliberate lock refresh use `dotnet restore <project> --force-evaluate -p:RestoreLockedMode=false`
  on affected entry points, review all changed `packages.lock.json` files,
  then repeat locked restore, Verify and Publish. See [BUILDING](docs/BUILDING.md).

## Debug, stop, edit and restart

Debug, published and installed copies share a per-session instance lock and
the user's real profile. Exit the installed or Release copy via **Exit Plan B
Windows** first. Back up profiles before persistence work. In the intended
interactive session, run this once per edit that needs a restart.

```powershell
& './PlanB Desktop/Restart-Debug.ps1'
```

The script asks a running Debug copy to exit, checks for a remaining
`PlanBDesktop` in this session, builds incrementally and starts the new EXE
in its own directory. A failed build leaves the app closed. For a build only,
including over SSH, run the first block below. Run the second in the desktop
session to launch the built app.

```powershell
$project = './PlanB Desktop/PlanB Desktop/PlanB Desktop.csproj'
dotnet build $project -c Debug -p:Platform=x64 --nologo
if ($LASTEXITCODE) { throw 'Debug build failed' }
```

```powershell
$exe = './PlanB Desktop/PlanB Desktop/bin/x64/Debug/net10.0-windows/win-x64/PlanBDesktop.exe'
Start-Process -FilePath $exe -WorkingDirectory (Split-Path -LiteralPath $exe)
```

To stop without rebuilding, or before overwriting a running Debug output tree,
wait for the GUI executable explicitly.

```powershell
$exe = './PlanB Desktop/PlanB Desktop/bin/x64/Debug/net10.0-windows/win-x64/PlanBDesktop.exe'
$quit = Start-Process -FilePath $exe -ArgumentList '--quit' -WindowStyle Hidden -Wait -PassThru
if ($quit.ExitCode -ne 0) { throw 'Debug shutdown failed' }
$session = (Get-Process -Id $PID).SessionId
Get-Process PlanBDesktop -ErrorAction SilentlyContinue | Where-Object SessionId -eq $session
```

Expect no remaining process in that session. `Program.cs` recognizes **only in
Debug** a sole `--quit` or `-quit` argument. `DebugShutdown.cs` uses a current-user
pipe keyed by session, not by checkout. It waits one second to connect, then
allows 15 seconds for the exchange and process exit. **No listener also returns
zero.** Check instance, session and build before retrying a locked file.
A Release executable can follow normal startup with this argument. Avoid forced
termination because shutdown flushes settings and restores desktop state.
For supported edits under Visual Studio use Debug | x64, F5, then Alt+F10 for
C# or WPF XAML Hot Reload. See [desktop development](docs/desktop-development.md).

## Build, test and publish from the console

Choose one target at a time. The wrapper restores its own inputs and writes
separate intermediates under `artifacts/`. Direct Debug outputs above have a
different location. For automation invoke `pwsh -NoProfile -File ./build.ps1`
with the same arguments and check the process exit code.

```powershell
./build.ps1 -Target Restore                # app, CLI and both test projects
./build.ps1 -Target Build -Profile x64     # Release app and CLI with analyzers
./build.ps1 -Target Test                   # both test suites with coverage
./build.ps1 -Target Verify                 # default, Release build plus Test
./build.ps1 -Target Publish -Profile x64   # self-contained desktop and CLI
```

Publish requires the profile. Test and Verify take no profile. Publish replaces
the fixed output tree after staging. Keep the entire folder together. It does
not install the application. After successful Publish, inspect or run it with

```powershell
$outDir = './PlanB Desktop/PlanB Desktop/bin/Release/net10.0-windows/publish-x64'
$cli = Join-Path $outDir 'PlanB.Cli.exe'
& $cli commands list --json
& $cli widgets list
& $cli config validate --config (Resolve-Path './samples/Configuration/shipped-default').Path --json
if ($LASTEXITCODE) { throw 'Sample validation failed' }
# Interactive desktop only, after exiting other copies
Start-Process -FilePath (Join-Path $outDir 'PlanBDesktop.exe') -WorkingDirectory $outDir
```

For fast feedback select a relevant test class, then broaden coverage as needed.
On Linux, `dotnet build 'PlanB Desktop/PlanB Desktop/PlanB Desktop.csproj' -c Debug -p:EnableWindowsTargeting=true`
can catch compilation errors. Windows-only native staging, WPF execution and
desktop tests still need Windows.

```powershell
dotnet test 'PlanB Desktop/Tests/PlanB Desktop.Tests/PlanB Desktop.Tests.csproj' -c Release -f net10.0-windows --filter 'FullyQualifiedName~BarBehaviorTests'
dotnet test 'PlanB Desktop/Tests/PlanBDesktop.FolderView.Tests/PlanBDesktop.FolderView.Tests.csproj' -c Release -f net10.0-windows --filter 'FullyQualifiedName~FolderViewSnapshotTests'
```

- Confirm the intended cases actually ran. The wrapper checks fresh TRX,
  failures, skips, discovery and coverage. Follow its printed
  `artifacts/runs/<id>/summary.json` to command logs, `results/` and
  `coverage/net10.0-windows/index.html`. Use a separate `-ArtifactsDirectory`
  for concurrent runs and avoid concurrent writes to the fixed publish tree.
- For a lifecycle failure showing only a child exit code, inspect the isolated
  `isolated.trx`, stdout and stderr in the receipts directory printed by
  `LifecycleTests.cs` on that machine. The inner assertion identifies the cause.
- [CI](docs/CI.md) also checks packaging, failure behavior and the published
  CLI. Inspect `.github/workflows/build.yml` and `.github/scripts/`. Changes to
  widgets or commands can affect `DesktopOfflineCliTests`, `Test-DesktopCli.ps1`,
  `Test-ConfigurationGuide.ps1`, layout tests and shipped samples together.
  Check the actual catalog before changing expectations.

## Develop remotely over SSH

Use the approved host and account for this session. The examples assume an
[OpenSSH server on Windows](https://learn.microsoft.com/en-us/windows-server/administration/openssh/openssh_install_firstuse)
and a client with `ssh` and `scp`. Keep hostnames, user names,
keys and credentials out of tracked files. Use the client's SSH config, verify
the server host key and use key authentication where available. An SSH login
does not establish which desktop the user is viewing.

### Prepare a checkout

Choose a short, writable, local Windows path for a separate checkout.
Below, replace `windows-dev` and `C:\src\windows`. The client examples work
from Bash or PowerShell. Explicitly invoke `pwsh` for PowerShell scripts,
since Windows OpenSSH can start in `cmd.exe`.
Inspect an existing checkout before changing it. For a new one, clone the
canonical repository first. Use the same branch and commit as the work
under review. The examples below use master for a clean baseline.

```sh
ssh windows-dev 'git --version'
ssh windows-dev 'pwsh -NoProfile -Command "dotnet --list-sdks"'
# Only for a new destination
ssh windows-dev 'git clone https://github.com/LuganoPlanB/windows.git C:\src\windows'
ssh windows-dev 'git -C C:\src\windows status -sb'
ssh windows-dev 'git -C C:\src\windows rev-parse HEAD'
ssh windows-dev 'pwsh -NoProfile -NonInteractive -File C:\src\windows\build.ps1 -Target Verify'
```

### Transfer edits

For a published feature branch, fetch it and fast-forward the corresponding
clean branch. For unpublished **tracked** edits, start with a clean remote
checkout at the exact local HEAD. Review the patch locally before transfer.
Use an unused transfer name, and run from the local repo root.

```sh
git diff --binary --output=../planb-review.patch HEAD
git apply --stat ../planb-review.patch
scp ../planb-review.patch windows-dev:planb-review.patch
```

Open `ssh -t windows-dev pwsh -NoProfile`
and run the following there. Stop on any mismatch.

```powershell
Set-Location C:\src\windows
$patch = Join-Path $HOME 'planb-review.patch'
git apply --check $patch
if ($LASTEXITCODE) { throw 'Check the base revision and working tree' }
git apply $patch
if ($LASTEXITCODE) { throw 'Patch failed' }
git status -sb
git diff --check
```

Transfer intended untracked source separately with paths preserved. Exclude
profiles, credentials, caches and generated output. Avoid mirroring over
someone else's changes. For another iteration use a fresh base or transfer
only the delta. Keep logs and the tested SHA plus patch identity. Retrieve
a specific run with `scp -r windows-dev:C:/src/windows/artifacts/runs/RUN_ID ./`
after reviewing its contents. Clean up only your own temporary files.

### Choose the right session

1. **Separate compilation from interactive testing.** SSH is useful for builds,
   unit tests and offline CLI commands. Check session IDs on Windows with
   `Get-Process -Id $PID | Select-Object Id,SessionId` and
   `Get-Process explorer,PlanBDesktop -ErrorAction SilentlyContinue | Select-Object Name,Id,SessionId`.
   SSH often runs in session 0. Multiple Explorer sessions may exist.
2. For the visual loop, keep a terminal open on the intended signed-in desktop
   in that same checkout. Edit or sync over SSH, then run `Restart-Debug.ps1`
   **in the desktop terminal**. For a remote build into that Debug tree, issue
   the Debug stop there first, build over SSH, then launch there. A prearranged,
   authorized interactive launcher can perform the desktop steps. Confirm the
   process path, session, visible bars and behavior. SSH alone cannot establish
   that the app appeared, that `--quit` reached it, or that live reload applied.
3. For reviewed physical tests follow [physical desktop testing](docs/physical-desktop-testing.md)
   with PowerShell 7.4+, an approved, unlocked local console and ordinary user
   privilege. RDP and SSH sessions do not meet that runner's console guard.
   Reserve installer, Explorer restart, DPI and display mutation scenarios for
   the appropriate controlled environment in [TESTING](docs/TESTING.md).

## Find the code

Paths in this table start in `PlanB Desktop/`. Trace a feature from registration
through its consumer and teardown. [Architecture](docs/ARCHITECTURE.md) and
[desktop development](docs/desktop-development.md) give longer walkthroughs.

| Area | Start with |
| --- | --- |
| Startup and shutdown | `PlanB Desktop/Program.cs` owns the STA entry point, session lock, Explorer check, settings and .NET host registrations. Follow `PlanBApplication.xaml.cs`, `DebugShutdown.cs` and `PlanBDesktop.Infrastructure/Services/LifecycleShutdown.cs`. Keep cancellation, endpoint shutdown, persistence, bar restoration and disposal ordered. |
| Services and Windows integration | `PlanBDesktop.Application` defines interfaces and structs. `PlanBDesktop.Infrastructure/Services` implements window, command, extension, reload and binding services. `WindowManager.cs` orchestrates screens. ManagedShell supplies shell notifications and app bars. `PlanBDesktop.Interop` owns native integration. |
| Settings and themes | Trace `PlanB Desktop/SettingsUI.xaml` and code-behind into `PlanBDesktop.Common/Settings.cs`, the consuming service, `SettingsStore` and `SettingsWriter`. Use existing dynamic resources, localization and [theme tokens](docs/theme-tokens.md). Check high contrast and live changes. |
| Bars and widgets | `PlanBDesktop.Common/BarLayout.cs` and `BarLayoutCompiler.cs` define the layout. Follow `PlanBDesktop.MenuBar`, `PlanBDesktop.MenuBarExtensions` and `PlanBDesktop.Taskbar`. Menu bar registration precedes taskbar registration. Check monitor changes, both edges, work area, popups, focus and auto-hide. See [layout](docs/bar-layout.md) and [widget SDK](docs/widget-sdk.md). |
| Quick console | `ConsoleMenuBarExtension.cs`, `QuickConsole.xaml` and `ConsoleInput.cs` in MenuBarExtensions. The CPU chip opens a transient multiline editor in the upper-right quarter of the monitor work area. Closing clears it. No shell execution or speech dependency. Legacy `action-center` layouts map to `console`. |
| Apps, pins and folders | `PlanBDesktop.AppGrabber` manages Programs and Quick Launch. Common's `StacksManager` persists folder locations. `FolderView` prepares sort snapshots for `StacksScroller`. Search inventory and cache live in MenuBarExtensions. Use synthetic folders for testing. |
| Names and privacy | Infrastructure's `WindowIdentityLookup`, `WindowMetadataService` and `WindowLabelSession` feed labels and aliases. Recheck window lifetime before publishing async results. Preserve [identity boundaries](docs/windows-application-identity.md) and [label rules](docs/application-label-surfaces.md). Keep titles, private paths and real app inventories out of fixtures and diagnostics. |
| Commands and input | See `PlanB Desktop/Services/DesktopActionRegistration.cs`, `CommandRegistry`, `DesktopBindingService`, [commands](docs/commands.md), [keybindings](docs/keybindings.md) and [task input](docs/task-input.md). Preserve stable IDs, context checks, registration rollback and native Explorer shortcuts. |
| CLI and configuration | `PlanB.Cli/Program.cs` calls `PlanB Desktop/Services/DesktopOfflineCli.cs`. Common owns parsing and compilation. Infrastructure's `DesktopConfigurationService` coordinates changes and `DesktopReloadEndpoint` handles explicit reload. |

Keep WPF and COM operations on their owning threads. Avoid blocking the UI with
disk scans and metadata lookup. Release timers, event handlers, native handles
and window hooks on detach, shutdown and failed startup. Monitor-specific
widgets need fresh views. Test reentrancy, especially close/deactivate events.

## Profiles, live editing and recovery

- Local `%LOCALAPPDATA%\plan-b-windows` holds `PlanBSettings.json`, backups,
  `Logs`, `lifecycle.jsonl`, recovery state and user extensions. Roaming
  `%APPDATA%\plan-b-windows` holds `PlanBAppConfig.xml`, `PlanBStacksConfig.xml`
  and `config\`. Exit the app and back up **both** before changing stored data.
- Prefer [customization](docs/customization.md) and [samples](samples/Configuration/README.md)
  for data changes. Optional schema-1 TOML files include `desktop.toml`,
  `menus.toml`, `aliases.toml`, `keybindings.toml`, `rules.toml` and the selected
  `themes/<name>.toml`. TOML overrides preferences without writing those
  overrides into JSON. Preserve validation and rollback across the whole
  configuration. Invalid edits keep the previous working generation.
- With the published `$cli` above, validate an absolute local config directory
  using `& $cli config validate --config (Join-Path $env:APPDATA 'plan-b-windows\config') --json`.
  An absent directory validates defaults. Validation covers portable syntax and
  schema. The running desktop checks monitor topology, native shortcuts and
  catalog references. In the **same user session**, `& $cli config reload --json`
  requests the desktop's own config. Exit 0 acknowledges a revision, 3 means
  invalid config and 5 means no instance. See [CLI exit codes](docs/desktop-cli.md).
- Startup waits about five seconds for Explorer in the current session.
  Inspect `lifecycle.jsonl` on startup failure. If Explorer is missing, use
  Task Manager to run `%WINDIR%\explorer.exe` in that session. Launch the app
  with `/recovery=true` to bypass optional extensions and custom legacy themes.
  TOML validation still runs. Follow [recovery](docs/RECOVERY.md) for reversible
  quarantine and [profile handling](docs/development-profile.md) for backups.

## Before handoff

- Match existing style and [.editorconfig](.editorconfig). Keep edits scoped.
  Add regression tests for changed behavior. Report commands, actual counts,
  failures and untested visual paths. A successful build alone establishes
  neither installation nor behavior in a running desktop.
- Follow [licensing](README.md#licensing-a-change). New original work uses
  `GPL-3.0-or-later` and SPDX copyright. Preserve inherited notices. Update
  [REUSE.toml](REUSE.toml) for assets and JSON without comment headers.
  With Python 3.12 in a virtual environment run
  `python -m pip install -r .github/reuse/requirements.txt` then `python -m reuse lint`.
- Packaging is separate from Publish. [RELEASING](docs/RELEASING.md) covers
  Inno Setup 6.4.3, `scripts/Build-Release.ps1`, WinSparkle, checksums and
  smoke tests. Use a clean checkout and fresh `artifacts/release` for packaging.
  The installer targets `%LOCALAPPDATA%\Programs\plan-b-windows`. Keep signing
  credentials out of the checkout. Release and deployment are separate actions.
