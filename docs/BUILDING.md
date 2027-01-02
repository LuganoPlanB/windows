<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation -->

# Build Plan B Windows

## Build and run on Windows 11

Use an AMD64 (x64) PC with Git, PowerShell 7 and a stable .NET SDK in the
10.0.4xx band. [global.json](../global.json) selects the latest installed patch
starting at 10.0.401. You can check it with `dotnet --version` from the repository
root. Installer builds use Inno Setup.

Close any earlier desktop version first. From the repository root in PowerShell,
build a self-contained copy and open its folder.

```powershell
./build.ps1 -Target Publish -Profile x64
if ($LASTEXITCODE -ne 0) { throw 'Publish failed' }
Set-Location '.\PlanB Desktop\PlanB Desktop\bin\Release\net10.0-windows\publish-x64'
```

If an earlier version starts at sign-in, turn that option off in the old version
before enabling it here. The installer uses a separate directory and leaves
earlier installations in place.

Leave Explorer running and start Plan B Windows from this folder.

```powershell
.\PlanBDesktop.exe
```

The companion executable is `PlanBDesktop.exe`. This command runs the app without
registering a replacement shell. Choose **Exit Plan B Windows** in the menu
to quit. Keep the whole publish folder together. If you lose the taskbar,
[restore Explorer](RECOVERY.md).

The folder also includes the [Plan-B configuration CLI](desktop-cli.md),
`PlanB.Cli.exe`, for offline validation, selected portable export and explicit
alias suggestions. It writes console output without starting a desktop.

## Publish profiles

| Profile | Runtime | Architecture / RID | Publish directory under `bin/Release` |
| --- | --- | --- | --- |
| x64 | .NET 10, self-contained | x64 / win-x64 | net10.0-windows/publish-x64 |

Use a [Windows release supported by .NET 10](https://learn.microsoft.com/en-us/dotnet/core/install/windows).
Only certain Windows 10 Enterprise and LTSC releases qualify. Windows 7, 8.1,
x86 and ARM64 are outside the build matrix. The solution excludes the old
Explorer prototype. The x64 profile enables `ENABLEFIRSTRUN` and uses
Nerdbank.GitVersioning.

## FreeJ startup splash

Windows Release publish downloads the latest [FreeJ Windows x64 SDK](https://github.com/dyne/freej/releases/latest)
and checks the archive against the release's SHA-256 digest. The runtime
and notices go under `FreeJ`. FreeJ looks for `frei0r-1` beside the host executable.
For a local Debug build, stage the runtime once from the repository root.

```powershell
./scripts/Get-FreeJ.ps1 -OutputDirectory 'PlanB Desktop/PlanB Desktop/bin/x64/Debug/net10.0-windows/win-x64'
```

The only packaged show source is `splashscreen/splash.js`. Before creating
desktop windows, C# captures the primary display and makes a smaller copy for
the Sobel filter. It writes both images and the show with its live playback
settings to a temporary directory. The SDK plays the show fullscreen in a
child process with a 20-second timeout. Plan B then removes the directory.

Startup requires neither PowerShell nor the FreeJ CLI. `Splash.ps1` remains
available in the source tree for standalone previews and renders. Missing
files and recovery mode skip the splash. Check
`%LOCALAPPDATA%\plan-b-windows\lifecycle.jsonl` for startup diagnostics.

## Build entry point

Run these commands from the repository root. Tests use the production
`PlanBDesktop.Common` assembly and its ManagedShell dependency.

```powershell
./build.ps1 -Target Restore                  # locked matrix and both suites
./build.ps1 -Target Build                    # the Release x64 production configuration
./build.ps1 -Target Build -Profile x64       # one production configuration
./build.ps1 -Target Test                     # both suites on .NET 10
./build.ps1 -Target Verify                   # full matrix, analyzers and tests
./build.ps1 -Target Publish -Profile x64     # one self-contained application tree
./.github/scripts/Test-Build.ps1              # isolated negative fixtures
./.github/scripts/Test-RuntimeMatrix.ps1      # shipping targets and lock fixtures
```

Build, Test and Publish restore their exact inputs in locked mode first.
Verify rebuilds the x64 production configuration with analyzers enabled,
then compiles and executes both test projects on net10.0-windows.
Repeated runs reuse restore intermediates but still compile the production
project and require new TRX files. A failed native command, missing SDK, absent
TRX, zero discovery, failure or skipped case fails the script. SDK lock checking
also applies to direct dotnet commands. Only an intentional refresh may disable it.

The build contract fixture suite explicitly exits successfully only after every
case passes. This prevents an expected failing child's exit code from leaking
into PowerShell CI runners. Assertion failures still terminate unsuccessfully.

Intermediates are separated by production profile and test suite under
`artifacts/`. Each invocation creates `artifacts/runs/<unique-id>/summary.json`,
command logs and fresh per-suite/framework TRX files. The summary records exit
codes, counts and test identities. Failure evidence is retained. Override the
intermediate/evidence root with `-ArtifactsDirectory <path>` if needed.

Test and Verify restore the pinned local ReportGenerator tool and collect
Coverlet Cobertura attachments for each suite and framework. The production
Common assembly and its real FolderView source must be present in every report.
Folder regressions must record positive FolderView line hits. Missing coverage
fails verification. Exact duplicate VSTest attachment mirrors are collapsed by
SHA256. Divergent attachments fail. Reports from both suites merge by source
within each framework into `coverage/<framework>/index.html`, `Cobertura.xml`
and `Summary.json` beneath the unique run. Coverage is measured on the single maintained target.
HTML generation runs on failures when coverage was produced, and CI uploads
the run directory including TRX, raw coverage and HTML with `always()`.
The report counts production assemblies only. Test assemblies, generated
WPF markup, obj files and GeneratedCode attributed code are excluded. Authored
async and lambda code remains instrumented. This baseline covers the production
assemblies loaded by the tests. GUI and whole-shell coverage remain unmeasured.

For offline tool restore, set `PLANB_TOOL_NUGET_CONFIG` to an existing private
NuGet config file outside the artifact directory, with trusted package sources.
Tool restore does not consume MSBuild's `RestoreSources` override. Keep private
feed configuration and credentials outside uploaded artifacts. No source config
is generated or copied by the build script.

Publish requires the x64 profile in the table below. It stages a new
tree and, after successful publication, replaces only that profile's fixed
input directory. It refuses destinations with reparse points. It does not
install, sign, package or distribute the desktop. CI runs Verify and checks the failure cases before packaging.

## Dependency locks

SDK projects share exact package declarations in `Directory.Packages.props`.
Package references keep framework conditions and private asset metadata in their
own project files. Transitive pinning is deliberately disabled: this migration
preserves the resolved dependency graph with the existing package versions.
`packages.lock.json` is tracked for every SDK project, including libraries,
because project references also participate in locked restore validation.
The runtime and platform defaults are win-x64 and x64 for all maintained SDK
projects. Plain dotnet commands and the solution use these defaults. Explicit
unsupported platforms or RIDs fail before restore or compilation. The locked
graph contains the net10.0-windows target and its win-x64 group.

From the repository root, restore the app and both test entry points:

```powershell
$projects = @(
    'PlanB Desktop/PlanB Desktop/PlanB Desktop.csproj',
    'PlanB Desktop/Tests/PlanBDesktop.FolderView.Tests/PlanBDesktop.FolderView.Tests.csproj',
    'PlanB Desktop/Tests/PlanB Desktop.Tests/PlanB Desktop.Tests.csproj'
)
foreach ($project in $projects) {
    dotnet restore $project --locked-mode
    if ($LASTEXITCODE -ne 0) { throw "Locked restore failed: $project" }
}
```

For an intentional dependency change, edit the central declaration and repeat
the loop with `--force-evaluate -p:RestoreLockedMode=false` replacing `--locked-mode`. Inspect every
changed lock file and compare `dotnet list <project> package --include-transitive
--no-restore --framework <framework>` for net10.0-windows.
Then repeat locked restore, tests and the x64 publish profile before accepting
the update. Do not regenerate lock files automatically when validation fails.
NuGet source and cache overrides belong in the invoking environment, never in
committed paths or lock files.

## Build an unsigned installer

Use Inno Setup 6.4.3 and follow the [release build and smoke test](RELEASING.md).

### Desktop Search

Windows x64 builds download the pinned libffssw SDK and verify the archive
and packaged files. Inno Setup includes the DLL and its license notices.
The [Microsoft Visual C++ x64 Redistributable](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist)
is required to load the upstream DLL.

The Search widget opens in **File search**. Select **App search** to search
applications from the user and common Start Menus and registered packaged apps.
The first App search reads the inventory; later typing reuses it. **Refresh apps**
reads it again, retaining the previous results if refresh fails. Alias and
application-name updates refresh captions without another inventory scan.
Distinct shortcuts keep their original launch arguments and packaged actions
keep their exact activation identity. Enter launches the current App result;
Escape clears the query, then closes the popup. File search remains independent
of App search and its inventory.

File search indexes file and folder names on the local drive that contains
the current user profile, usually `C:\`. For a profile on a network share,
it scans `C:\`. **Build search index** starts the first libffssw scan. Plan B
saves a private folder inventory in its local profile. On later launches,
search can use the saved names while a background pass checks directory IDs
and timestamps and relists changed directories. Search results are checked
for current visibility before display.

File and folder creates, deletes, and renames update the affected listings
and newly added subtrees. Downloads and Documents on the profile drive use
priority watchers. The app searches under the current user's permissions and
skips reparse point subtrees.
**Settings → Advanced → Open Desktop Search Log** opens the readable
scan and watcher log, including warnings grouped by folder.

### WinSparkle release builds

Publishing a versioned Windows x64 release downloads the pinned WinSparkle
archive, verifies its checksums, and stages the x64 DLL, signature verifier,
and upstream license notices for Inno Setup. Development builds skip that
download. Set `PLANB_UPDATE_PUBLIC_KEY` to enable the updater in a versioned build.

Plan B Windows resumes interrupted installer downloads from its local profile.
The pinned WinSparkle verifier checks the complete installer against the
embedded public key before launch.
