<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation -->

# Unified Search verification

Keep the baseline oracle in [search-baseline.md](search-baseline.md). This
candidate introduces a dispatcher-owned `ApplicationSearchSession` shared by
Search views. Only initial App use and explicit refresh harvest the Start Menus
and registered apps, on a dedicated STA worker. Concurrent refresh requests share
one operation; caller cancellation revokes that view's wait without canceling
another view. Failures retain the last good snapshot; an initial failure remains
settled until explicit refresh, including during typing or another view's reopen.
Candidate preparation finishes before inventory and snapshot publication. Alias, metadata and catalog
events rebuild safe cached captions and ordinals on the dispatcher without a
shell scan. Warm queries filter the prepared generation without `Prepare` or
property notifications. Views own query generations and result leases; late
publication, mode switches, closed views and stale actions cannot activate.
App loading, empty and unavailable states have dedicated English/Italian strings
with the existing English fallback. File states retain their existing messages.
Single-monitor commands select the first registered Search view; multi-monitor
commands select the first view on the cursor's monitor.

## Native console tests

On the pinned Windows x64 SDK, from the exact candidate checkout:

```powershell
dotnet restore 'PlanB Desktop/PlanB.Cli/PlanB.Cli.csproj' --locked-mode --force
dotnet test 'PlanB Desktop/Tests/PlanB Desktop.Tests/PlanB Desktop.Tests.csproj' -c Release -f net10.0-windows --filter 'FullyQualifiedName~ApplicationSearchTests|FullyQualifiedName~SearchBehaviorBaselineTests|FullyQualifiedName~CatalogApplicationNamesTests|FullyQualifiedName~DesktopSearchTests' --logger 'trx;LogFileName=search-harvest.trx' --results-directory artifacts/search-harvest-results
dotnet test 'PlanB Desktop/Tests/PlanB Desktop.Tests/PlanB Desktop.Tests.csproj' -c Release -f net10.0-windows --filter 'FullyQualifiedName~PhysicalDesktopTests|FullyQualifiedName~MenuBarWidgetTests' --logger 'trx;LogFileName=search-integration.trx' --results-directory artifacts/search-harvest-integration
```

The focused fixtures use owned directories and synthetic app/package descriptors.
They cover coalescing, cancellation, failure/recovery, alias refresh, exact profiles,
zero warm preparation/harvest, the production strict harvester on a dedicated STA
with only injected owned roots and synthetic registered descriptors, shared views,
bounded synchronous/asynchronous initial failures, failed preparation followed by
alias changes, disposal, stale query completion and mode/close activation fences. App-mode tests leave the file index
unbuilt and inject a throwing file adapter, so successful app results cannot rely
on loading libffssw. The separate physical fixture verifies real input and UIA;
console results cannot establish visible behavior. Retain all failures and actual
TRX identities/counts. Full `./build.ps1 -Target Verify` remains the L1 gate.
The routing regression attaches two logically active controls to a managed
detached PresentationSource and checks production target selection without an
HWND. Actual command/popup behavior belongs to the physical fixture, where both
registered controls are loaded and visible; unloaded-popup coercion cannot hide
an attempted second toggle.

## Paired performance comparison

Build the latest reflection-only host once and use that identical host for both
reviewed production directories:

```powershell
dotnet build 'PlanB Desktop/Tests/PlanBDesktop.SearchBaselineHost/PlanBDesktop.SearchBaselineHost.csproj' -c Release --artifacts-path artifacts/search-harvest-host
./scripts/Compare-Search.ps1 -ParentBin $parentBin -CandidateBin $candidateBin -HostDll $hostDll -OutputDirectory $freshOutput
```

The parent must be the exact accepted L2.1 source (`67c6177a` plus its accepted
baseline patch), not another copy of the new API. The host calls the parent's
actual `CatalogApplicationNames.Search` and the candidate's actual
`ApplicationSearchSession.Search`. The runner rejects two new APIs masquerading
as a comparison. It uses deterministic 100/500/2000 inventories with pins,
duplicate paths/captions, 45 owned files and separate Release x64 STA processes
outside coverage. It retains two parent noise rounds, then at least five pairs
per size, alternating which side starts. Extend a noisy size with `-Counts 2000
-Pairs 15` and fresh output. Preserve every raw receipt, child exit and log.

Compare median/p95 warm queries, calling-STA allocations, notifications and actual
candidate harvest/preparation counters. Candidate warm deltas must be zero; the
parent preparation count is source-derived. Ordered app/file result digests and
shared profile/launch assertions must match. Review cold preparation, actual
detached first App use/reopen, small catalogs and File search separately. Parent
first-open constructs Programs; candidate first App use constructs default File
Search and switches to App, including its initial session refresh. These are
distinct production entry paths, not a renamed pure filtering benchmark. Shell
enumeration latency is excluded by the controlled provider, and calling-thread
allocation counters exclude file-worker allocations. Do not claim a gain within
noise or adopt a material cold/small/file regression. No timer or periodic
refresh is added to App search; investigate recurring idle activity if observed.

## Reviewed physical Search host

The `Search` scenario is available only through the existing independently
reviewed physical channel. Hosted admission is unchanged; do not fabricate hosted
environment variables, bypass the console check, use a direct host invocation or
relax source cleanliness. Review [physical desktop testing](physical-desktop-testing.md)
in full. A clean immutable reviewed source snapshot, complete source/binary
inventory, approved review digest, absent real profiles and an unlocked ordinary
physical console are required. An uncommitted development candidate alone is
not physical-run authorization. The supervisor must resolve the reviewed
snapshot through its existing authority; these commands grant no commit or
desktop permission.

First run the read-only capability probe in that console:

```powershell
pwsh -NoLogo -NoProfile -NonInteractive -STA -File scripts/PhysicalDesktop.ps1 -Operation Probe
```

Build production and the controlled host against the exact output:

```powershell
./build.ps1 -Target Build -Profile x64
dotnet build 'PlanB Desktop/Tests/PlanBDesktop.ComponentHost/PlanBDesktop.ComponentHost.csproj' -c Release -f net10.0-windows -p:Platform=x64 -r win-x64 -p:RestoreLockedMode=true "-p:PlanBComponentBin=$bin" --artifacts-path artifacts/physical-search-host
pwsh -NoProfile -File .github/scripts/Test-PhysicalDesktop.ps1
```

Use a fresh external review/run ID for **scenario `Search`** at each required
target: Low = 1366x768 / 96 DPI / 100% effective text, High = 1920x1080 / 144 DPI /
125% effective text. Pin the complete host/production file inventories and all
required physical scripts including `PhysicalScale.Common.psm1`. Review the
exact incoming baseline and any display/scale-change consent separately. Use the
existing approved interactive launch mechanism; SSH Session 0 does not qualify.
For each reviewed scale, the exact wrapper sequence is:

```powershell
pwsh -NoLogo -NoProfile -NonInteractive -STA -File scripts/PhysicalDisplay.ps1 -Operation Prepare -Preconfigured -ReviewFile $review -ReviewSha256 $digest
pwsh -NoLogo -NoProfile -NonInteractive -STA -File scripts/PhysicalDesktop.ps1 -Operation Run -ReviewFile $review -ReviewSha256 $digest
pwsh -NoLogo -NoProfile -NonInteractive -STA -File scripts/PhysicalDisplay.ps1 -Operation Restore -ReviewFile $review -ReviewSha256 $digest
pwsh -NoLogo -NoProfile -NonInteractive -STA -File scripts/PhysicalDisplay.ps1 -Operation VerifyRestore -ReviewFile $review -ReviewSha256 $digest
```

`-Preconfigured` mutates no display settings and requires the exact target. When
separately approved, omit it only under the existing reviewed preparation rules.
Always retain successful and failed preparation, run, cleanup and baseline
restoration receipts. Do not start another run until restoration passes.

The fixture uses the real ToggleSearch command, production popup, native mode
selection/typing/Enter/Escape, current real row UIA invocation, UIA refresh/index
buttons, cached reopening, failure/recovery, alias updates, a second view, File
paging and controlled exact-path activation. No installed app or user file is
executed. Input is admitted by the existing owned-foreground/hit-test helper.
Each key verifies WPF keyboard focus and the native focus process immediately at
injection, including after intentional selector focus. Text/list keys never repair
missing production focus. A held first harvest verifies App focus before completion
and that switching to File prevents late completion from moving focus. Every toggle
checks that the second loaded, visible synthetic view stays inactive.
Popup presentation is awaited before first input. Keys and row/button UIA actions
wait up to 15 seconds for the existing foreground, presentation, ownership,
occlusion and hit-test checks; waiting never activates a window or sends input.
Readiness is checked again immediately before use and after intentional focus.
The report keeps the last allowlisted readiness reason and primitive control-state
booleans. Failures retain bounded stage/type/HResult fields without exception
messages, stacks, handles, paths or arbitrary control text. Cleanup failures retain
the same sanitized diagnostics and keep the run failed. Search/session/appearance
resources are released once before closing the window and shutting down the
application, including on failure; outer fallback cleanup uses the same lifetime.
The production body paints with `SearchResultBackground0`; status text uses
`SearchResultText`. High contrast maps Search backgrounds/text to the system
window/text pair. The physical fixture uses those exact production resources
and popup template, without inserting a backing surface or changing hit testing.
Its host fits the visible heading/header so the popup does not cover spare space
in a fixed-height host. Owned input/capture geometry includes the same nine
integer 1/8,4/8,7/8 samples as `WindowUnoccluded`, classified as source, owner,
other owned window, other process or none. It publishes only owned bounds,
screen/body coverage and classifications, never foreign handles, titles, process
identities or geometry. Diagnostics do not replace the original native checks.
Capture also waits for the real popup root's fade opacity to settle, then presents
composition frames before taking the existing protected crop.

`SearchSurfaceRenderingTests` renders the actual production body without a
synthetic background for File-unbuilt, App-empty and App-refresh-failed states.
Six cases cover the compiled theme, supported dark Search resource overrides
and high contrast at 100%/125% text, checking sampled pixel opacity and state-text
contrast of at least 4.5:1. These offscreen results do not prove native window
coverage, physical focus, popup shadows or actual high-contrast OS rendering.
The fixture initializes pack parsing and WPF resource plumbing explicitly before
constructing the pack URI, so a standalone filtered run does not depend on suite
order or create an Application instance. It requires the actual body brush's
alpha to be exactly 255 and its opacity, and the body's opacity, to be exactly 1.
An isolated 8x8 fill with that same brush must render alpha 255 in every pixel.
The nine real-control sample pixels permit alpha 254 or 255: retained native R5
drawings showed one-unit 8-bit compositing rounding at antialiased overlap points.
Transparent holes still fail, as do translucent source brushes. Theme matching
compares exact color/opacity values rather than requiring shared brush identity.
The root handoff includes `l22-render-r6.ps1`: it copies only this regression into
an exact R4 source checkout, requires six failures specifically for rendered
opacity, then requires six passes on R5. Keep all red/green TRX and logs.

Since painting and high-contrast resources affect cold Search construction,
repeat the existing legacy-parent comparison against the new candidate. Also
use the handoff's `l22-cold-r5.ps1` for the direct R4/R5 comparison, with the same
reflection host and separate reviewed production directories:

```powershell
./l22-render-r6.ps1 -ExpectedCandidatePatch $candidatePatchSha256
./l22-cold-r5.ps1 -ParentBin $r4Bin -CandidateBin $r5Bin -HostDll $hostDll -OutputDirectory $freshR4R5Comparison
./scripts/Compare-Search.ps1 -ParentBin $acceptedL21Bin -CandidateBin $r5Bin -HostDll $hostDll -OutputDirectory $freshLegacyR5Comparison
```

The direct runner requires the session API on both sides, retains two parent
noise rounds and five alternating pairs at each of 100/500/2000, and checks
identical results/dispatch plus zero warm work on both sides. Inspect cold open,
descriptor, reopening and File measurements against noise; no speedup or
regression acceptance follows from a script pass alone.
UIA queries are scoped to owned process handles. Crops use the existing protected
opaque backdrop, bounds, DPI, containment and pixel checks. Require current
visible named rows, actual keyboard focus, unclipped glyphs and privacy canaries.

Retain `Search-after-cold-<resolution>.json` and these PNG/UIA pairs under
`component/`: `search-app-{Low,High}`, `search-app-refresh-failed-{Low,High}`,
`search-app-aliased-{Low,High}`, `search-file-{Low,High}`. Inspect both modes at
both targets; a component pass does not replace image inspection or restoration.
After both Search modes finish, the same run mounts the production navigation
and Quick Launch controls over the synthetic inventory. Inspect
`retirement-menu-{Low,High}` and `retirement-quick-launch-{Low,High}` PNG and UIA
pairs. The fixture checks the current menu roots, pin order, exact focused
shortcut dispatch, safe names and fit at both scales.

## Result activation lifetime

WPF leaf MenuItem invocation raises PreviewClick before queuing Click after
render. MenuBase may close the menu during that preview, which revokes Search's
current action lease. Rows bound to an owner Activation callback therefore set
StaysOpenOnClick; the owner validates the current row/generation and closes only
after dispatch. Clearing the callback restores the legacy framework default.
The generation, membership, revision, closed-view and stopped-view guards remain
unchanged. This applies to App and File rows and the shared mouse/UIA leaf path;
text/list keyboard activation already enters the owner directly. Refresh/build
UIA targets are Buttons and do not use MenuItem PreviewClick.

SearchResultAutomationTests exercises an actual resource-injected SearchResult
bound to the owner's real current App/File Entry and activation callback, including
its real CommandParameter binding, IInvokeProvider, framework PreviewClick and
queued Click. The owner's deferred list template stays unrealized: without an
Application.Resources theme, a nested default constructor cannot resolve its
StaticResource before joining the ancestor tree. The separate actual control
stays loaded in a managed PresentationSource during invocation and stale checks;
no Application instance or global resource mutation is needed. A controlled
preview hook models MenuBase's conditional close branch without a native popup.
It also checks once-only dispatch, retained stale callbacks/providers after a
new lease, and legacy fallback restoration. The root handoff's
l22-invoke-r8.ps1 copies only this regression into exact R6 production and
requires two intended lifetime failures before two R7 passes. This headless
regression is not nested-template resource-resolution or physical UIA-provider/RPC
evidence. The real physical scenario still exercises those paths unchanged.

The physical scenario retains native owned-row/UIA assertions, waits for actual
bindings, and records at most eight nonprivate state snapshots around preview,
submenu closure, pattern return and routed Click. Values include launch count,
generation/revision/current membership, callback binding, mode, row loaded state
and popup state. It verifies the prior keyboard dispatch sequence exactly and
fails early on duplicate UIA dispatch. No captions, paths, model strings or
window/process identities enter these diagnostics.

## File build focus

Index publication can enable input and collapse Build before BuildAsync finishes
its cache work. Search restores focus at that enabled transition, independently
of query completion or cancellation. Focus is queued at Input priority after
render/loaded work with the existing open/mode/epoch checks. Build completion
does not issue a late focus request, and a superseded epoch cannot refresh a new
mode/open episode. This changes neither close/disposal lifecycle nor stale-action
validation.

SearchFileFocusTests runs the actual build click handler and owned one-file index
with held synthetic queries. DispatcherHooks observes only the actual owner's
FocusInput delegates: two cases require a ready-input focus request before the
query completes and forbid a later request; two preserve mode/close supersession.
The private dispatcher delegate field is checked explicitly. This is headless
scheduling evidence, not actual keyboard-focus evidence. The root handoff's
l22-focus-r9.ps1 applies exact R8 production plus only this test, requiring two
intended ordering failures and two R9 passes.

The physical scenario now waits for completed build and actual production input
focus before editing, records bounded epoch/query/focus state, then types the
File query through the same native key helper without establishing focus. Paging,
list navigation, exact native activation and two-step Escape retain their real
key/focus/ownership gates. No harness focus is supplied after build. The existing
working-area popup limit, opaque-body sampling, fade settlement and capture
privacy checks remain; File query clearing may resize the popup, so each later
key still rechecks native readiness.

The held-query regression waits for the actual async-void Build button handler's
`SynchronizationContext.OperationCompleted`, then drains the observed FocusInput
operations before checking for late requests. A passive context wrapper retains
the original dispatcher transport and priority; no sleeps or production test seam
are used. An idle marker alone is insufficient because a task continuation using
RunContinuationsAsynchronously may not yet have posted back to the dispatcher.
The standalone R10 runner retains exact R8 production for both intended red cases.
