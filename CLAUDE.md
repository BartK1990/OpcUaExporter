# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

This repository holds **two applications** that share one OPC UA client library.

**OPC UA Exporter** is a Windows desktop app (WPF host + Blazor Hybrid UI) that connects to OPC UA servers, browses their address space, reads/writes/subscribes to live tag values, and exports selected tags to CSV, JSON or Excel.

**OPC UA Bridge** is a headless client-to-server gateway, installable as a Windows service. It holds one supervised, auto-reconnecting session to an unreliable upstream OPC UA server and mirrors that server's address space on its own `opc.tcp` endpoint, so an application that kept losing its connection can point at the bridge instead and stop noticing the outages.

OPC UA communication uses the native **OPCFoundation UA-.NETStandard** SDK directly from C# — there is no Python subprocess or embedded runtime. [README.md](README.md) is kept in sync with this architecture.

The solution has ten projects, described under "Architecture" below: the exporter's two hosts over the same UI — the shipped WPF desktop shell and a cross-platform browser host used for development and end-to-end tests — the bridge's service host, the libraries behind them, a simulation OPC UA server, and three test projects.
## Before starting work

Always check that the working branch is on the latest `master` first: `git fetch origin master`, then compare (`git rev-list --left-right --count HEAD...origin/master`). If it is behind, bring `origin/master` in before making changes, and say so in your reply.

## Commands

**On Linux (including cloud/CI sessions), use the solution filter.** `OpcUaExporter.Wpf` is `net8.0-windows` and can never build there, so `dotnet build OpcUaExporter.sln` will always fail on that project. That failure is expected and unrelated to code correctness — don't try to "fix" it.

```bash
dotnet build OpcUaExporter.Linux.slnf          # everything except the WPF shell
dotnet test tests/OpcUaExporter.Tests
dotnet test tests/OpcUaBridge.Tests --filter "Category!=Integration"
```

Exporter (Windows only):
```bash
dotnet build OpcUaExporter.sln
dotnet run --project src/OpcUaExporter.Wpf
```

Run the UI in a browser instead of WPF (any OS), optionally against the bundled simulation server:
```bash
dotnet run --project tools/OpcUaExporter.SimServer      # opc.tcp://localhost:4840
dotnet run --project src/OpcUaExporter.Web              # http://localhost:5081
```
The browser host is on 5081 so it can run beside the bridge's dashboard, which is on 5080. The simulation server's `opc.tcp://localhost:4840` is the bridge's default upstream endpoint, so `SimServer` + `OpcUaBridge.Host` is a complete gateway to try locally.

Exporter tests (any OS — neither project references the WPF shell):
```bash
dotnet test tests/OpcUaExporter.Tests       # unit tests
dotnet test tests/OpcUaExporter.E2ETests    # Playwright/Chromium UI tests against the sim server
```
The E2E tests need a Playwright Chromium build (`PLAYWRIGHT_BROWSERS_PATH`, or `pwsh tests/OpcUaExporter.E2ETests/bin/Debug/net8.0/playwright.ps1 install chromium`; in cloud sessions it is preinstalled at `/opt/pw-browsers`).

Publish (self-contained; always publish the WPF shell, never a library):
```bash
dotnet publish src/OpcUaExporter.Wpf -c Release -r win-x64 --self-contained true
```

Bridge (runs anywhere):
```bash
dotnet run --project src/OpcUaBridge.Host                  # dashboard on http://127.0.0.1:5080
dotnet run --project src/OpcUaBridge.Host -- --check-config
dotnet publish src/OpcUaBridge.Host -c Release -r win-x64 --self-contained true
```

### What the tests do and don't cover

The exporter's unit tests cover the platform-independent pieces (models, the diagnostics buffer, path layout, DI wiring). UI and live-session behaviour is covered by `tests/OpcUaExporter.E2ETests`, which start `OpcUaExporter.SimServer` and `OpcUaExporter.Web` in-process and drive the real pages in headless Chromium. When changing UI, add or extend an E2E test, and look at the result (Playwright screenshot) rather than assuming CSS/markup changes render as intended. Only the WPF shell itself is untested — keep it thin.

The bridge's tests go further. Its **integration tests start a real OPC UA server in-process and connect a real client to it**, and they run on Linux — the OPC UA SDK is cross-platform. `EndToEndGatewayTests` stands up a second server as a stand-in plant server and drives browse → capture → resolve → subscribe → mirror against it. They are excluded from the default run because they are slow and generate certificates:

```bash
dotnet test tests/OpcUaBridge.Tests --filter "Category=Integration"
```

Prefer extending those over adding a fake when changing anything in the gateway's data path. They are what catches the joins between pieces that unit tests each pass in isolation.

## Architecture

```
  Desktop exporter                                         Headless gateway
  ────────────────                                         ────────────────
src/OpcUaExporter.Wpf          src/OpcUaExporter.Web      src/OpcUaBridge.Host
  (net8.0-windows, WinExe        (net8.0, browser host      (net8.0, Web SDK,
   → OpcUaExporter.exe)           for dev and E2E tests)     → OpcUaBridge.exe)
      │                              │                           │ references
      └──────────────┬───────────────┘                     src/OpcUaBridge.Core
                     │ references                            (net8.0, class library)
src/OpcUaExporter.UI                                             │
  (net8.0, Razor class library)                                  │
      │ references                                               │
src/OpcUaExporter.Core                                           │
  (net8.0, class library)                                        │
      │                                                          │
      └──────────────────────────┬───────────────────────────────┘
                                 ▼
                          src/OpcUaShared
                     (net8.0, OPC UA client primitives)
                                 │
            OPCFoundation UA-.NETStandard → OPC UA server (network)

  tools/OpcUaExporter.SimServer — a simulation OPC UA server for development and E2E tests; not shipped.
```

Two rules keep this honest, and both are enforced by tests:

- **`OpcUaExporter.Core` and `.UI` must never take a WPF or Windows-only dependency**, which is what keeps them buildable and testable off Windows. When the UI needs something only the host can do, declare an abstraction in `Core/Abstractions/` and implement it in both hosts (`OpcUaExporter.Wpf` and `OpcUaExporter.Web`).
- **`OpcUaBridge.*` must never reference `OpcUaExporter.Core` or `.UI`.** They share the OPC UA client code, not the desktop application; letting the exporter in would drag CsvHelper, an Excel writer and a `%LocalAppData%` path layout into a Windows service that wants none of them. `ArchitectureTests` in `tests/OpcUaBridge.Tests` asserts this, along with `OpcUaBridge.Core` taking no ASP.NET Core dependency.

### OpcUaShared — the OPC UA client, shared by both applications

`RootNamespace` is `OpcUaExporter`, so the types here keep the namespaces they had before the split (`OpcUaExporter.Models`, `.Services`, …). That is deliberate: it let the extraction happen without touching a single `.razor` file, test or `using` elsewhere. Keep new types in namespaces that match.

The operation primitives all **take a session the caller owns** rather than creating one. That is the whole point of the split: the exporter opens a session per operation, while the gateway drives the same code against one long-lived, supervised session.

- **Configuration/OpcUaApplicationConfigurationFactory.cs** — builds and validates the client `ApplicationConfiguration` and ensures the app certificate. Takes an `OpcUaApplicationIdentity` and an `IOpcUaPkiLocation`, which are the only two things that genuinely vary between the two applications.
- **Abstractions/IOpcUaPkiLocation.cs** — where the certificate stores live. `%LocalAppData%\OpcUaExporter\pki` for the desktop app, `<exe>\pki\client` for the service.
- **Certificates/CertificateTrustStore.cs** — pending/trusted server certificates. Untrusted ones are captured for a human to decide on, never auto-accepted or silently dropped.
- **Sessions/OpcUaSessionFactory.cs** — endpoint selection and session creation. (Namespace is `Sessions`, plural, because the singular collides with `Opc.Ua.Client.Session` at every use site.)
- **Operations/** — `OpcUaBrowser`, `OpcUaValueReader`, `OpcUaValueWriter`, `OpcUaNodeInspector`, `OpcUaSubscriber`, `OpcUaDataTypes`. `OpcUaBrowser.BrowseAsync` is the progressive deep scan (publishes each node's children as they arrive via `OpcTag.PublishChildren`, children sorted by NodeId) and `FetchChildrenAsync` is the one-level fetch an on-demand expand needs; both share a caller-owned `DataTypeNameCache`, which must be cleared before browsing a server afresh because its keys are session-scoped NodeIds. The bridge's namespace capture calls `BrowseAsync` without a cache and gets a fresh one. `OpcUaSubscriber` returns an `ILiveSubscription` (`Services/ILiveSubscription.cs`) whose monitored items can be added and removed in place. Note `OpcUaValueReader` has two read paths: `ReadDescribedAsync` costs two round trips per node to fetch display names and data types (right for a table a human is reading) and `ReadValuesAsync`/`ReadAttributeAsync` batch to the server's `MaxNodesPerRead` (the only viable path at a few thousand tags).
- **Discovery/OpcUaServerScanner.cs** — port scanning and endpoint capability discovery.
- **Services/OpcUaClientService.cs** — a façade over the above that opens and closes a session per call, preserving the exact public surface the exporter has always used. The one exception is the long-lived *interactive* session behind `BrowseChildrenAsync`, so repeated on-demand expands neither pay for session setup nor queue behind the deep scan; `ResetInteractiveSessionAsync` closes it. That session is façade state by design — the primitives still take the session as a parameter.

### OpcUaExporter.Core — models and services

- **AppPaths.cs** — the only place that knows about `%LocalAppData%\OpcUaExporter\` (overridable with the `OPCUAEXPORTER_DATA_DIR` environment variable, which the E2E tests use). Everything persisted (`pki\`, `crash.log`, `app-settings.json`, `last-profile.txt`) is addressed through it; add new persisted state here rather than recomputing the directory.
- **ServiceCollectionExtensions.cs** — `AddOpcUaExporterCore()`, the single registration point for the services below. All singletons so Blazor components share state; uses `TryAdd*` so a host can pre-register its own implementation of an abstraction.
- **Abstractions/IFileDialogService.cs** — native save/open/confirm/message dialogs. Blazor Hybrid has no browser file picker, so the shell supplies these. `NullFileDialogService` is the default and cancels every prompt (component tests, previews).
- **`OpcUaClientService` now lives in `OpcUaShared`** (see above), not here, though its namespace and public surface are unchanged.
- **Services/OpcUaService.cs** — the stateful façade Blazor components bind to. Owns `ConnectionProfile`, the browsed `TagTree`, `LastReadings`, busy/status flags, and fires a `StateChanged` event that pages subscribe to for re-rendering (this is a manual pub/sub, not Blazor's built-in state binding — pages call `Opc.StateChanged += StateHasChanged` in `OnInitialized` and unsubscribe in `Dispose`). Also owns cross-cutting live-data features layered on top of one subscription: CSV recording (wide-format, one column per subscribed tag) and the live trend chart's node selection. All public async operations are wrapped through the private `RunSafe` helper, which sets `IsBusy`/`StatusMessage`/`HasError` uniformly and swallows `OperationCanceledException` into a status message.
- **`DiagnosticsLogService`** — a bounded (500-entry) ring buffer of timestamped diagnostic strings, written to by the OPC UA client during connect/browse/etc. and displayed on both applications' Diagnostics pages. Lives in `OpcUaShared/Services/`.
- **Services/ThemeService.cs** — light/dark theme flag persisted to `AppPaths.SettingsFile`.
- **Models/ExportModels.cs** — `ExportOptions` and `ExportFormat`, which are the exporter's alone. The OPC UA domain models (`OpcTag`, `TagReading`, `ConnectionProfile`, `NodeDetails`, …) live in `OpcUaShared/Models/OpcModels.cs`, still in namespace `OpcUaExporter.Models`.

### OpcUaExporter.Web — the browser host (dev/test)

- **OpcUaExporterWebApp.cs** — builds the ASP.NET Core app (Blazor Web App, interactive server, prerendering off) that renders the same `Routes` component; `Program.cs` just runs it, and the E2E tests start it in-process on a free port. Static web assets are enabled in every environment so `_content/OpcUaExporter.UI/...` resolves from any entry assembly.
- **Components/App.razor** — host page; the counterpart of the WPF `wwwroot/index.html`. **Keep their `<link>`/`<script>` lists in sync.**
- **Services/BrowserFileDialogService.cs** — `IFileDialogService` over the browser's `prompt`/`confirm`/`alert`. Registered scoped (it needs the circuit's `IJSRuntime`); nothing singleton may depend on `IFileDialogService`.
- Local, single-user host: services stay singletons, so all tabs share one connection like the desktop window. Not meant for deployment.

### tools/OpcUaExporter.SimServer and tests/OpcUaExporter.E2ETests

- **SimServer** — OPC UA server (`SimServerHost.StartAsync(port)`) with `Objects/Simulation/{Dynamic,Static,Deep}`: once-a-second changing values, writable tags of every type in the UI's write list (plus a `BaseDataType` one that needs the manual type override, a read-only one and a read-only `StringArray`), a changing `Int32Array`, and a 5-level branch. Extend it when a feature needs a node shape it doesn't have yet.
- **E2ETests** — `E2EEnvironment` (collection fixture) owns the sim server, Chromium and an isolated `OPCUAEXPORTER_DATA_DIR`; `UiTestBase` gives each test a fresh web app + page and fails it on any page error or HTTP ≥ 400. Helpers: `BrowseSimServerAsync`, `ExpandAsync`, `SelectTagsAsync`, `TreeRow`, `SelectedRow`.

### OpcUaExporter.Wpf — the shell

- **App.xaml.cs** — WPF entry point. Builds the DI container (registers `WpfFileDialogService` first, then calls `AddOpcUaExporterUi()`) and hooks global unhandled-exception handlers that log to `AppPaths.CrashLogFile`.
- **MainWindow.xaml.cs** — hosts the `BlazorWebView` and assigns its `Services`. Deliberately thin; it has no `[JSInvokable]` methods.
- **Services/WpfFileDialogService.cs** — `IFileDialogService` over `Microsoft.Win32` dialogs, marshalled onto the dispatcher (Win32 common dialogs need an STA thread).
- **wwwroot/index.html** — the BlazorWebView host page (keep its asset list in sync with `OpcUaExporter.Web/Components/App.razor`). Its `<link>`/`<script>` tags point at `_content/OpcUaExporter.UI/...`, where the Razor SDK publishes the UI library's static assets. Keep it free of app logic.

### UI structure (src/OpcUaExporter.UI/Components/)

- **Routes.razor** — the Blazor router mounted as the WebView's root component (named `Routes`, not `App`, so it isn't confused with the WPF `App`).
- **Pages/Index.razor** — main tag-browser page: sidebar (connection form + certificate trust UI) + tag tree (`TagNode.razor`, recursive) + readings table + CSV/JSON export + recording controls + live trend chart. Largest file in the project; most feature wiring happens here.
- **Pages/ConnectionSettings.razor** — profile save/load, security mode/policy, authentication.
- **Pages/ServerDiscovery.razor** — host/port scanning UI driven by `OpcUaService.QuickScanAsync`/`FullScanAsync`/`CustomScanAsync`.
- **Pages/Diagnostics.razor** — renders `DiagnosticsLogService.Entries`.
- **TagNode.razor** — recursive tree node component for the tag browser.
- **ThemeToggle.razor** — light/dark switch bound to `ThemeService`.
- **wwwroot/js/** — small JS interop helpers referenced by the host page: `resizable-panes.js` and `resizable-columns.js` (drag-resize for the layout), `trend-chart.js` (renders the live trend chart; fed via JSInterop from `Index.razor`, driven by `OpcUaService.TrendUpdate`), `theme.js` (`appTheme.set`, applies `data-theme` to the document). File dialogs are **not** JS interop — inject `IFileDialogService` instead.

### Key flows to know before changing subscription/recording/trend code

`OpcUaService` keeps exactly **one** active subscription (`_activeSubscription`, an `ILiveSubscription`) shared by live readings, CSV recording, and the trend chart. Subscription changes are **queued, not awaited**: UI actions (`ToggleTagSubscribe`, `SubscribeSelected`, `TrendSelected`, `AddToTrend`, `StopSubscription`, deselecting a tag) only change the requested set via `ChangeDesiredSubscription` and return immediately; `RunSubscriptionSyncLoopAsync` debounces bursts, then reconciles the live subscription to the latest requested set — opening it, adding/removing monitored items in place (`ILiveSubscription.UpdateAsync`, no new session), or stopping it. A newer request supersedes one still debouncing; anything that must wait for the result (e.g. `StartRecordingAsync`) awaits `WaitForSubscriptionSyncAsync`. Trended tags are always a subset of the requested set. Recording and the trend chart both consume updates from the same `ApplySubscriptionUpdate` callback rather than having independent subscriptions — keep that invariant when touching this area.

Browsing is likewise background work: `BrowseAsync` does not set `IsBusy` (only `IsBrowsing`). The client builds the tree top-down and publishes each node's children as soon as they are fetched (`OpcTag.PublishChildren`), so the tree fills in live. Any node not scanned yet (`OpcTag.CanLoadChildren`) can be expanded on demand (`OpcUaService.LoadChildrenAsync` → `OpcUaClientService.BrowseChildrenAsync` → `OpcUaBrowser.FetchChildrenAsync`, over a reused interactive session); whichever of the two browsers publishes a node's children first wins, and the other reuses those `OpcTag` instances.

### OpcUaBridge.Core — the gateway

Namespace `OpcUaBridge`. No hosting or UI dependency, so all of it is testable on any OS.

- **BridgePaths.cs** — every file the bridge touches, resolved from `AppContext.BaseDirectory`. A Windows service starts with its working directory set to `C:\Windows\System32`, so **nothing in the bridge may compose a path from `Directory.GetCurrentDirectory()`**. `Logs\`, `config\` and `pki\` all sit beside the executable, which is also what makes the install one portable folder.
- **Configuration/** — `BridgeOptions` and `BridgeOptionsValidator` (fails startup on configurations that would run but misbehave), plus `AddOpcUaBridge()`, the single registration point. `ValidateDataAnnotations()` inspects only `BridgeOptions`' own properties, every one of which is a nested options object with no attribute on it, so `BridgeOptionsValidator` applies each section's `[Range]`/`[Required]` itself — without that the bounds throughout `BridgeOptions.cs` are decoration. Add a bound as an attribute and it is enforced; put a rule in the validator only when no attribute can express it.
- **Upstream/UpstreamConnectionManager.cs** — the supervised session. Keep-alive monitoring, `SessionReconnectHandler`, a watchdog for keep-alives that simply stop arriving, and exponential backoff with jitter. Splits failures into transient (retry forever) and unrecoverable (`Faulted`, wait for an operator) — retrying a rejected certificate every second buries the real problem and loads a server that has already said no. The SDK's reconnect handler has no deadline of its own, so `Bridge:Upstream:ReconnectResumeTimeoutMs` (default 2 min) bounds how long the bridge lets it try to resume a dropped session before abandoning it and opening a fresh one, as a service restart would. Note the handler's completion callback with a **null** `Session` means "aborted, keep-alive recovered on the existing session", not "still trying" — it calls back once and then stops. `UpstreamReconnectIntegrationTests` covers both. **All of its state belongs to the supervisor loop**: SDK keep-alive and reconnect callbacks, and the dashboard's reconnect button, only post an event to a channel the loop drains, and other threads read an immutable published snapshot. There are no locks in it — add a new input as an event, not as a field another thread writes.
- **Namespaces/** — the captured address space. `INamespaceSnapshotStore` is read-only and is what the entire runtime pipeline is injected; `INamespaceSnapshotWriter` is held **only** by `NamespaceCaptureService`, which is reachable only from an explicit operator action. That type split is how "the saved namespace never changes without an explicit command" is enforced structurally rather than by convention — keep it that way.
- **Tags/** — `TagRegistry` (dense array of `MirrorTag`, indexed by a contiguous `int`) and `TagValueStore` (the hot path: allocation-free publishing with coalescing dirty flags).
- **Acquisition/** — `SubscriptionAcquisitionEngine` and `PollingAcquisitionEngine` behind `IAcquisitionEngine`, with `AcquisitionCoordinator` starting and rebuilding them as the connection comes and goes. One publish pipeline runs per subscription, so `MaxItemsPerSubscription` (default 10 000, hard cap 50 000) is really a choice about how many to run: 64 000 tags is 7 subscriptions, and was 65 at the old default of 1000. `SamplingIntervalMs` defaults to `-1` — the OPC UA value for "follow the publishing interval" — because `QueueSize` is 1, so sampling faster only makes the plant server take samples it then discards. The server revises both intervals and the engine logs what it actually agreed to. `Bridge:Acquisition:Deadband` (off by default) attaches a server-side `DataChangeFilter`; it triggers on `StatusValue`, never value alone, because a tag going bad must reach the downstream application even when its number has not moved.
- **Server/** — `BridgeServer` (`StandardServer`), `MirrorNodeManager` (`CustomNodeManager2`), `MirrorValueApplier` (batched value application) and `UpstreamWriteRouter` (write pass-through). Mirrored namespace indexes cannot match the upstream's — this server's own application URI occupies index 1 — so `MirrorNodeManager` logs the resolved table every start and warns about the shift; clients must resolve by URI.
- **Tags/TagStalenessMonitor.cs** — re-evaluates cached value status on its own loop for as long as the upstream is down. Sweeping once when the link drops is not enough: at that moment nothing is old enough to have passed the grace period.
- **Certificates/ExporterCertificateImporter.cs** — copies `%LocalAppData%\OpcUaExporter\pki` into the bridge's client store, so an operator migrating from the desktop app does not have to re-trust anything on the plant server.
- **Diagnostics/ProcessCostSampler.cs** — processor time, allocation rate, thread-pool throughput, busiest single thread, memory and GC counts for this process, sampled between calls. The dashboard shows these beside the value and publish rates so "the bridge is using CPU" can be told apart from "the bridge is using CPU for nothing" without attaching a profiler to a Windows service. `AcquisitionStatistics.PublishesReceived` counts every publish response including empty ones, because a server that answers a publish request the instant it arrives turns the SDK's publish pipeline into a hot loop that no other figure reveals.

### OpcUaBridge.Host — the service

- **Program.cs** — sets the working directory to `AppContext.BaseDirectory` as its **first statement**, then builds the host with an explicit `ContentRootPath`. Both are needed; see the comment there.
- **BridgeLogging.cs** — Serilog, configured in code so the 30 MB / 10 file limits cannot be lost to a careless `appsettings.json` edit. The file sink is asynchronous and non-blocking because a disk stall must never hold up the SDK's publish thread.
- **BridgeConfiguration.cs** — the settings layers and the order they override each other: `appsettings.json` (shipped, replaced by the next release) → `appsettings.production.json` beside the exe (one installation's own settings, never in the repo or a release package, so an upgrade cannot overwrite it) → `config\appsettings.Local.json` (a developer's override) → `OPCUABRIDGE_*` environment variables → the command line. `WebApplication.CreateBuilder` has already added `appsettings.json` and `appsettings.{Environment}.json` against its own content root — and on a default install the environment *is* `Production` — so these are re-added explicitly against `AppContext.BaseDirectory` to make the order deterministic and the same off Windows. They are not duplicates; a test pins the precedence.
- **BridgeCommands.cs** — `--check-config` (which also prints each settings file and whether it was found), `--check-pki`, `--import-exporter-certificates`, `--show-namespace`.
- **Components/Pages/** — Dashboard, Tags (virtualized), Namespace (capture with diff and confirm), Diagnostics.

### Key flows to know before changing gateway code

**Namespace indexes are session-scoped.** A snapshot records namespace **URIs**, and `TagRegistry.ResolveAgainst` rebuilds every upstream NodeId from its URI on each new session. Never persist or reuse a bare `ns=N;…` across sessions: servers reorder their namespace array across restarts, and the failure mode is the mirror serving completely different tags while reporting them `Good`.

**The value path must not allocate or block.** `TagValueStore.Publish` runs on the SDK's publish thread for every value of every tag. A test asserts it allocates nothing. Values reach the mirror through `MirrorValueApplier`, which batches them under a single node-manager lock — per-value locking would contend with every downstream browse and read.

**Writes are never queued.** A write held during an outage and replayed on reconnect would apply a setpoint minutes late to a process that has moved on. `UpstreamWriteRouter` fails immediately with the upstream's own status code.

**CPU tracks the value rate, and almost nothing else.** Measured on Linux, Release, against a stand-in plant server, as a percentage of one core: 5000 tags idle with the upstream down is 0.9%; acquiring 5000 values/s is 1.4%; 50 000 tags acquiring ~43 000 values/s is 6.5%; the same with a downstream client monitoring all 50 000 (≈37 800 values/s out) is 31.5%. Serving values downstream costs roughly 4× what acquiring them does, per value. Two consequences when tuning: subscribing upstream only to what downstream asks for saves the cheaper half, and a deadband — which removes the value at the source, before the network, this process and the mirror all pay for it — is the larger lever. The dashboard's Runtime cost card reports this figure live, beside the value rate, so a real regression can be told from a busy plant.

## Project-specific conventions

- Modern, non-deprecated APIs only for OPC UA certificate handling (per `.github/copilot-instructions.md`) — when working in `OpcUaShared`'s certificate/security code, prefer current OPCFoundation SDK APIs over older/obsolete overloads.
- Services are DI singletons; new services that hold per-session state should follow the same pattern (register in `AddOpcUaExporterCore()`, inject into Razor pages with `@inject`) rather than introducing scoped/transient lifetimes that wouldn't fit the single-window app model. Only genuinely Windows-specific services are registered in `App.xaml.cs`.
- **The exporter's** OPC UA client/PKI/log/settings state lives under `%LocalAppData%\OpcUaExporter\` (or `OPCUAEXPORTER_DATA_DIR` when set) — address it through `AppPaths`, never by recomputing the directory. That includes the client's certificate store: `OpcUaClientService` lives in `OpcUaShared`, which cannot see `AppPaths`, so `AddOpcUaExporterCore()` hands it `AppPaths.PkiDirectory` as its `IOpcUaPkiLocation`. The bridge keeps its own state beside its executable (see below).
- Anything the UI needs from the host goes through an abstraction in `OpcUaExporter.Core/Abstractions/`, implemented in **both** hosts: `OpcUaExporter.Wpf/Services/` and `OpcUaExporter.Web/Services/`. Do not reintroduce static `[JSInvokable]` bridges: they hard-code the host assembly name and cannot be substituted in tests.
- The UI library's static assets are addressed as `_content/OpcUaExporter.UI/...` from the host page. Renaming the UI assembly changes that path.
- **Shared code goes in `OpcUaShared`, and it takes the session as a parameter.** Anything that opens its own session cannot be reused by the gateway, which has exactly one and must keep it. If the exporter needs create-use-dispose semantics, that belongs in the `OpcUaClientService` façade, not in the primitive.
- **The bridge keeps its state beside its executable**, addressed through `BridgePaths` — never `Directory.GetCurrentDirectory()`, which is the system directory when running as a service.
- The bridge holds **two OPC UA identities**: a client one the upstream server trusts (`<exe>\pki\client`) and a server one downstream clients trust (`<exe>\pki\server`). They are deliberately separate key pairs; don't merge them.
- `Bridge:Upstream:ClientApplicationName` defaults to **`OpcUaExporter`**, not `OpcUaBridge`. The SDK finds the application certificate by subject name, so this is what lets an operator copy their working exporter certificate store across and connect without touching the plant server. Changing it means issuing a new certificate and trusting it upstream.

## Model routing for subagents

You (the main session, Opus) are the planner and reviewer. You are explicitly allowed
and expected to delegate work to subagents to save cost. Keep for yourself only what needs
deep reasoning; hand the rest to a cheaper subagent (`.claude/agents/`).

**Do it yourself (Opus):**
- Understanding the request, designing the approach, breaking work into steps
- Architecture decisions, tricky bugs, security-sensitive code, public API changes
- Reviewing subagent output before telling the user it is done

**Delegate to `implementer` (Sonnet):**
- Writing or changing code once the plan is clear (one well-scoped step per call)
- Writing tests, refactors with a clear target, docs updates

**Delegate to `scout` (Haiku):**
- Finding files, symbols, usages, config values; summarizing what a module does
- Any "where is X / how is X used" question that needs many file reads

**Delegate to `runner` (Haiku):**
- Running builds and tests (`dotnet build` / `dotnet test`; on Linux use `OpcUaExporter.Linux.slnf`) and reporting a short summary of failures

**How to delegate:**
- Give each subagent a self-contained brief: goal, files involved, constraints,
  what "done" looks like. It does not see this conversation.
- Run independent subagents in parallel; never let two subagents edit the same files.
- Do not delegate tasks that are a single edit or a single command: just do them.
- If a subagent's result is wrong or incomplete twice, take the step over yourself.
- Always verify the result (read the diff, check test output) before reporting success.
