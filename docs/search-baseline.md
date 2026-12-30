<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation -->

# Search behavior baseline

The accepted parent is `67c6177a22729bd2db7730308fcee2b2f3cbd822`.
These fixtures freeze behavior before unified Search and Programs retirement.
They use synthetic descriptors, owned shortcuts and temporary files. They never
enumerate the operator's installed applications or execute an application.

`SearchBehaviorBaselineTests` exercises the existing private owned-directory
scanner with separate synthetic User and Common Start Menu trees. Two actual
shortcuts share `C:\Synthetic\Code.exe` and retain distinct arguments and icons.
Their complete byte hashes remain unchanged through result and alias queries.
Pins win over path-only copies; case-insensitive duplicate paths collapse while
different shortcuts remain distinct. The exact ordinal selects the original
action. Controlled production launch collaborators receive each shortcut path
with null arguments (the shell reads the original link) and the exact packaged
AUMID. This is native shortcut parsing and launch orchestration, not native app
execution or real package registration discovery. The packaged descriptor is
synthetic. File search captures 8, 40 and 72 limits over 45 owned files, verifies
prefix stability and preserves the exact path passed by the result binding.
A detached STA test instantiates the actual `SearchResult` XAML, verifies the
bound `DesktopSearchMatch`, and raises its MenuItem click. Recording callbacks
check the original path, failure notification and invalid-model no-op. The public
XAML constructor still uses the existing shell launcher and error dialog; only
the internal fixture constructor supplies callbacks and local icon resources.

Run the focused suite on Windows x64, with SDK 10.0.405 and effective resource
language recorded:

```powershell
dotnet test 'PlanB Desktop/Tests/PlanB Desktop.Tests/PlanB Desktop.Tests.csproj' -c Release -f net10.0-windows --filter 'FullyQualifiedName~SearchBehaviorBaselineTests|FullyQualifiedName~CatalogApplicationNamesTests|FullyQualifiedName~DesktopSearchTests' --logger 'trx;LogFileName=search-baseline.trx' --results-directory artifacts/search-baseline-results
dotnet build 'PlanB Desktop/Tests/PlanBDesktop.SearchBaselineHost/PlanBDesktop.SearchBaselineHost.csproj' -c Release --artifacts-path artifacts/search-baseline-host
```

The separate console host runs Release x64 STA without coverage, debounce or
visible windows. Pass the reviewed Release production binary directory and the
built host DLL. Each invocation starts a separate process and retains raw
measurements, result digests and binary hashes. Inventory sizes are 100, 500 and
2000, plus ten case-duplicate paths, with ten pins and repeated captions. Settle
metadata and dispatcher work before warm samples. The cold app sample measures
descriptor preparation plus the first query. File samples retain initial build
and settled queries over the same 45 owned files. Allocation counters measure
the calling STA thread only; file-index worker allocations are excluded.

An independent descriptor set also exercises actual Programs first-open and
reopen refresh: construct production `ProgramsMenu`, attach it to a managed
detached `PresentationSource`, await WPF's real Loaded event, then invoke
`FocusSearchBox` and pump its STA dispatcher until the async cache publication
finishes. No IsLoaded flag or production lifetime guard is overridden. The
provider counts actual `GetApps` calls but supplies synthetic descriptors; its
latency is not native shell discovery. Keep `programs.firstOpen` (including
detached construction/layout) and `programs.reopenRefresh` separate from the
isolated query samples. The same production control also verifies an exact
ordinal query, empty results and original-action dispatch to a recording provider.
This verifies the detached control lifecycle, not visible popup presentation,
native keyboard focus or UIA. A failure to acquire a genuine Loaded lifetime
fails this workload rather than reporting a fabricated initial-open result.

```powershell
./scripts/Measure-SearchBaseline.ps1 -ProductionBin $productionBin -HostDll $hostDll -OutputDirectory artifacts/search-baseline-rounds
```

This runs two baseline rounds with five fresh processes per inventory size and
retains separate round median/p95 timings for app/file queries, cold preparation,
file build, Programs first-open and reopen refresh, plus allocations and query
notification counts. Preparation
counts are explicitly source-derived for the parent, not runtime instrumentation;
refresh their derivation before comparing a candidate. The isolated query's
shell scan count is zero because this workload supplies the inventory. Programs
records its own provider refresh count. It does not measure native shell scanning,
visible popup rendering, UIA, idle CPU or native activation.
For a candidate, alternate at least five parent/candidate fresh-process pairs for
each size using this same host and inspect cold and file samples separately.
Extend the sample when noise or a borderline result prevents a conclusion.
An isolated query gain does not establish an initial-open or end-to-end gain.

`LauncherNamesScenario` remains guarded for fresh hosted Low/Create and
High/Verify jobs as documented in TESTING.md. These console assertions reuse its
Code profiles, misleading shortcut labels, packaged identity, ordinal and alias
oracles. `LauncherSearchOracle` is compiled into both the baseline fixtures and
the hosted scenario: exact two-profile captions and reference-preserving dispatch
use the same assertions, retaining the hosted scenario's existing check IDs.
The host's detached Programs dispatch invokes the real handler with the current
model, whereas LauncherNames requires a real visible realized row. Nonvisual
evidence does not replace its visible-row, UIA, focus or clipping evidence.
No existing hosted or physical admission guard is relaxed by this fixture.

## Shared consumer map

All source paths below start at `PlanB Desktop/`. Recheck current source before
retirement; this map records the accepted parent.

| Boundary | Current ownership and consequences |
| --- | --- |
| `PlanBDesktop.AppGrabber/AppGrabberService.cs` | `GetApps` scans user/common Start Menu directories and registered Store apps on each call; the Store list has a lock. `ProgramList` also calls `GetApps`. `PathToApp` keeps the link path and projects only its target. Discovery's merge uses model equality, while Search deduplicates action paths. |
| `PlanBDesktop.MenuBar/ProgramsMenu.xaml.cs` | `FocusSearchBox` starts one asynchronous scan per open. `SearchApplications` combines pins, saved categories and discovered descriptors. Refresh prepares that collection; every query calls `CatalogApplicationNames.Search`, which prepares again. Alias/metadata changes queue a dispatcher refresh. Closing revokes publication through menu lifetime; click/Enter use the original action. |
| `PlanBDesktop.AppGrabber/CatalogApplicationNames.cs` and `ApplicationInfo.cs` | Captions use safe executable or exact AUMID identity, optional cached metadata and aliases. Pin order reserves ordinals; Search establishes ordinals before filtering and limiting. Preparation notifies display/accessibility fields and invalidates name peers. Metadata uses bounded background readers. Preserve identity, weak ownership and dispatcher behavior. |
| `PlanBDesktop.MenuBarExtensions/SearchMenuBarExtension.cs`, `Search.xaml.cs` | One file index is shared across per-monitor views. File mode is opt-in build, 150 ms debounce, cancellation, initial limit 8 and expansion by 32. Enter expands the page. Stop detaches change events and cancels pending requests; the last view disposes the index. |
| `PlanBDesktop.MenuBarExtensions/DesktopSearchIndex.cs`, `DesktopSearchInventory.cs`, `DesktopSearchCache.cs`, `LibffsswSearchSeed.cs` | Separate libffssw drive inventory, immutable generations, priority watches, saved cache, bounded query worker and timer reconciliation. Keep file building, caching, updates and disposal independent of app discovery. `SearchResult.xaml(.cs)` binds and activates the exact file path. |
| `PlanBDesktop.AppGrabber/QuickLaunchManager.cs`; `PlanBDesktop.Taskbar/QuickLaunchButton.xaml.cs`, `SupportingClasses/DockAppLaunch.cs` | Retained pin order, exact action, task identity, verbs and outcome-aware dock launch. These continue to need a reduced catalog after Programs retirement. |
| `PlanBDesktop.AppGrabber/ApplicationDiscoveryService.cs`; desktop `Program.cs` and `SettingsUI.xaml.cs` | Alias suggestions consume catalog targets, exact registered AUMIDs and active-window identities through bounded snapshot callbacks. Suggestions do not use Programs scans or captions. Keep alias discovery and editor independent of retired category UI. |
| `PlanBDesktop.MenuBar/MenuCatalogSource.cs`, `MenuSources.cs`; desktop `Services/NativeActionTargets.cs` | Saved app/category menus capture current action references and reject changed generations. Retire programs/category/app sources and catalog references deliberately; preserve retained commands and pin actions. |
| `PlanBDesktop.AppGrabber/AppGrabberTaskCategoryProvider.cs`; taskbar `TaskBarPresentation.cs`, `TaskWidgetRuntime.cs`, `Taskbar.xaml.cs` | Explicit saved category associations feed task grouping. This is retirement scope; do not silently keep category behavior through the remaining catalog. |
| Desktop `Program.cs`, `Services/FirstRunService.cs`, `Services/SettingsUIService.cs`, `Welcome.xaml.cs`; AppGrabber commands/editor and `CatalogEditor.cs` | Composition, first-run category import, editor entry points and persistence overlap retired and retained features. Delete only exclusive paths after checking pin/alias consumers and legacy-data recovery. |

For unified Search, keep shell discovery out of typing, coalesce refreshes and
preserve the last good session snapshot on failure. Two views must share its
inventory while owning their result/cancellation lifetimes. Alias/metadata refresh
must not rescan. Reuse this oracle and the same Search host for retirement checks.
