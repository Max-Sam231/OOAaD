# SpaceBattle (OOAnD) — Memory Bank Context

## 1. Project Overview & Team
Server-side space-combat game engine for the Object-Oriented Analysis and Design course (2nd semester). Game rules, entity types, composite actions, and atomic operation order (`CheckFuel before Move`) are declared in JSON rules and assembled dynamically inside `IoC` scopes (`INV-1..INV-9`).

* **Team:** Maxim Maryutin, Ivan Chvalyuk, Dmitry Zyuzin.
* **Canonical Repo & Stack:** `SpaceBattle/SpaceBattle.sln` (`SpaceBattle.Lib`, `SpaceBattle.Server`, `SpaceBattle.Tests`), C# / `.NET 10`, ASP.NET Core Kestrel (MVC controllers + WebSockets), Roslyn (`Microsoft.CodeAnalysis.CSharp 4.12.0`), xUnit, NSubstitute, Coverlet (**mandatory threshold: `100%` line and `100%` branch**).

## 2. Closed Binary Contracts (`SpaceBattle/Common/`)
Binaries are carried over from the course base package without decompilation or modification:

* **`Common/core.dll` (`namespace App`):** `ICommand { void Execute(); }`, `Ioc.Resolve<T>(string dependency, params object[] args)`, strategy update key `"Update Ioc Resolve Dependency Strategy"`.
* **`Common/scopes.dll` (`namespace App.Scopes`):** `InitCommand` (`new InitCommand().Execute()`), `"IoC.Register"`, `"IoC.Scope.Create"`, `"IoC.Scope.Create.Empty"`, `"IoC.Scope.Current"`, `"IoC.Scope.Current.Set"`, `"IoC.Scope.Current.Clear"`, `"IoC.Scope.Parent"`.

## 3. Current Modules & IoC Keys (`SpaceBattle/`)
* **Value types (`SpaceBattle.Lib/Struct/`):** `Vector` (`sealed class`, defensive array clone, 0 LINQ, `Dimension`), `Angle` (`readonly struct`, per-instance `Denominator`, default `8`, overflow-safe `+`, zero static state per `INV-8`).
* **Operation interfaces (`-ing`, `SpaceBattle.Lib/Interfaces/`):** `IMovingObject`, `IRotatingObject`, `ICollidingObject`, `ICommandInjecting`, `IShootingObject`, `ICommandReceiver`, `ITorpedoMovementProvider`, `IReadOnlyGameObjectRepository`, `IWritableGameObjectRepository`, `IGameObjectIdSource`.
* **Derived property strategy (`SpaceBattle.Lib/Adapters/`, `D-010`):** `VelocityFromAngleAndSpeedStrategy` registers `[assembly: Dependency(typeof(IMovingObject), "Velocity", typeof(VelocityFromAngleAndSpeedStrategy), "Resolve")]` with `MidpointRounding.AwayFromZero`.
* **Commands, Repositories & Game loop (`SpaceBattle.Lib/`):** `MoveCommand`, `RotateCommand`, `ShootCommand`, `MacroCommand`, `AuthorizeCommand`, `CheckCollisionCommand`, `CommandInjectableCommand`, `SendCommand`, `DelegatingCommand`, `Game`, `InSeparateScopeCommand`, `GameObjectRepository`, `EnumerableGameObjectRepository`, `RegisterIoCDependency*`.
* **IoC keys registered by `SpaceBattle.Lib`:**
  * `"Commands.Move"`, `"Commands.Rotate"`, `"Commands.Shoot"`, `"Commands.Torpedo.Move"`, `"Commands.Macro"`, `"Macro.Move"`, `"Macro.Rotate"`, `"Commands.Send"`, `"Commands.CommandInjectable"`, `"Commands.Authorize"`, `"Actions.Start"`, `"Actions.Stop"`, `"Game.Repository.ReadOnly"`, `"Game.Repository.Writable"`.
* **Adapter code generation (`SpaceBattle.Lib/Adapters/`, `D-003`, `D-007`–`D-009`):** `"Adapters.Factory"`, `"Adapters.<I.Name>"`, `"<I.FullName>.<Property>"`, `".Set"`, `"Commands.Factory"`, text templates `"Adapters.Template.{Class,Property,Getter,Setter,CommandFactory}"`, per-version `"Adapters.Assemblies"` compiled into the target type's `ALC`.
* **Server thread & quantum detachment (`SpaceBattle.Lib/Server/`, `D-004`, `D-014`):** `ServerThread : ITryCommandReceiver` (`TryReceive`, `Receive`, `Start`, `Join`); `RegisterIoCDependencyServerThread` registers `"Server.Thread.{Create,TryEnqueue,Stop.Hard,Stop.Soft,Quiesce}"`; `GameQuantumState` / `GameQuantumCommand` support `IsDetached`, `Detach()`, `Reattach()`.
* **Complete in-memory 2PC game transactions (`SpaceBattle.Lib/Transactions/`, `D-006`, `D-015`):** `RegisterIoCDependencyTransactions` registers `"Game.Transactions"` (`ReferenceEquals + Ordinal` key comparer, `DeletedSentinel`, `ITransactionParticipant`: properties → `Repository` → `Outbox`), `"Game.Item.{Transactional,Create}"`, `"Game.Repository.{ReadOnly,Writable}"` (`TransactionalGameObjectRepository`), `"Game.Command.Receiver"` (`TransactionalCommandReceiver`), `"Commands.InTransaction"`.
* **Declarative JSON & Text rules + Value codecs (`SpaceBattle.Lib/Rules/`, `D-011`, `D-018`, `D-019`, `D-022`, `D-025`):**
  * `RegisterIoCDependencySnapshotCodecs` registers `"Snapshot.Codecs"` (`SnapshotValueCodecs` with `ReadItem`, per-instance `Angle.Denominator`, 0 LINQ `Vector`).
  * `RegisterIoCDependencyGameRules` registers `"Game.Rules.{Parse,TextToJson,ParseText,Apply,RegisterNamed}"`, `"Game.Item.Create"`, `"Game.Entity.Template.Resolve"`, `"Game.Victory.TargetType"`, `"Commands.InTransaction"`, `"Game.State.Reindex"`.
  * `GameRulesTextBuilder` translates 4-clause Russian rule text to `game-rules.json`; `GameRulesParserBuilder` + `TopologicalOrderBuilder` parse JSON with deterministic Kahn sort and cycle detection; `RegisterGameRulesCommand` populates L4 `GameScope`.
* **4-level scope tree & lock-free plugin hot-reload (`SpaceBattle.Lib/Scopes/`, `D-012`, `D-020`):** `RegisterIoCDependencyScopeHierarchy` registers `"Server.Scope.{Root,Holder,Proxy}"`, `"Scopes.Base.{Initializer,Build}"`, `"Scopes.Plugins.Load"`, `"Scopes.Game.Create"`, `"Scopes.HotReload"`, `"Game.Create.Scoped"`. Game lookup depth is strictly 4 (`GameScope → ProxyScope → GameBaseScope_vN → RootScope`).
* **Consolidated Server API & MVC Host (`SpaceBattle.Server/Api/`, `SpaceBattle.Server/`, `D-013`, `D-023`, `D-024`, `D-025`):**
  * Single `SpaceBattle.Server/Api/` layer (`namespace SpaceBattle.Server.Api` + `Api.Controllers`; zero `SpaceBattle.Lib/Endpoint/`): `Broadcast/`, `Controllers/` (`HealthController`, `WebSocketController`, `AdminController`, `MigrationController`), `Messaging/`, `Registration/` (`RegisterIoCDependencyEndpoint`, `RegisterIoCDependencyEndpointGameBase`, `RegisterIoCDependencyGameStep`), `Routing/` (`GameRouter`, `GameReceiverRegistry`, `ThreadGameEndpointRoute`, `DeliverMessageCommand`, `LocalEndpointGameSending`), `Steps/` (`GameStepState`, `NonBlockingStepValidating`), `ApiRouter`.
  * `SpaceBattle.Server` root: `Program` → `ServerBootstrap` + `ServerRegisterController` (`ServerRuntimeContext`, `ServerOptions`, `ServerExceptionRecording`, isolated L2A `serverScope` + L2B `GameBaseScope_vN` at `depth == 4`, `--plugins-dir`).
* **Deadlock-free `GameProxy`, 2-process HTTP migration & `ServerSnapshot` (`SpaceBattle.Server/Transfer/`, `D-005`, `D-014`, `D-018`–`D-021`, `D-025`):**
  * Single `SpaceBattle.Server/Transfer/` layer (`namespace SpaceBattle.Server`; zero `SpaceBattle.Lib/Transfer/`): `GameProxy` (`TryPeek -> TryReceive -> TryDequeue`, `2*T` quarantine `"Game.Transfer.Quarantine"`), `GameSnapshot` v2 + `ActiveActionRegistry`, `RegisterIoCDependencyTransferableGame` (`"Game.Create.Transferable"`, `"Game.Restore"`, `"Game.Transfer.Remote"`, `"Server.Snapshot.{Store,Capture,Restore}"`), `HttpGameTransferTransport`, `AsyncChannelCommandReceiverFactory`, `AtomicSnapshotFileStore`, `TransferHttpRequestBuilder`, exposed via `MigrationController` (`POST /migrate/{start,import,forward}`) and `AdminController` (`POST /admin/shutdown?snapshotPath=...`).
* **Implemented Specs `05`–`07`:** collision matrix + fuel/destroy/victory gameplay + E2E (`05`, `D-026`), HMAC auth/roles + `State`-driven spectator mode + Control API + `/metrics` (`06`, `D-027`), core `if`/GoF `State` refactoring (`06b`, `D-029`), standalone Vue 3 + Vite + Canvas dashboard in `dashboard/` + `scripts/start-cluster.sh` (`07`, `D-028`).
* **Course lecture context:** `контекст/транскрипт ПЗ/ПЗ_7_паттерн_state.md` (GoF `State` as DFA, zero-parameter `Next()`, eliminating `if`s, LL(1) grammars).

## 4. Harness & Status
* Architectural invariants (`INV-1..INV-9`): [`.agents/rules/ooand-invariants.md`](../.agents/rules/ooand-invariants.md) (`always_on`).
* Workflow: `docs/DECISIONS.md` (`egm-brainstorm`) → `docs/designs/<slug>.md` (`egm-draft`/`egm-review`/`egm-resolve`) → TDD (`csharp-developer`) → `adversarial-skeptic` + `spec-review` (`code-reviewer-qa`).
* `main` is protected by ruleset `auto merge`: changes only via PR, 0 required approvals, required check `build-test-coverage` (strict).
* [x] Archived 1st-semester `main` to `archive` and deployed team harness in `main` (`D-001`).
* [x] Remediated `ooand-lint-gate` & `dotnet format` violations (`D-002`, `docs/designs/linter-compliance-cleanup.md`).
* [x] Reconciled Fork A + Fork B + Day-0 Spec `01` (`docs/designs/01-reconciliation-and-value-types.md`, PR `#74`).
* [x] Implemented Spec `02` — declarative JSON & text rules (`D-022`), Kahn `"A before B"` `MacroCommand`, 4-level scope tree, lock-free plugin hot-reload (PR `#75`).
* [x] Implemented Spec `03` — MVC Kestrel WebSocket host (`D-023`, `D-024`), $O(1)$ routing, non-blocking step validation, throughput benchmarks (PR `#76`).
* [x] Implemented Spec `04` — consolidated `SpaceBattle.Server/Transfer/` + `MigrationController` (`D-025`), deadlock-free `GameProxy`, 2-process HTTP migration (`2*T` quarantine), quiesced `ServerSnapshot`, and full 2PC game transactions (PR `#77`).
* [x] Implemented Spec `05` — collisions, 2PC `SectorGrid`, fuel/ammo/combat/victory GoF `State`, E2E (PR `#79`).
* [x] Implemented Spec `06` + `06b` — HMAC auth/roles, `State`-driven spectator mode, Control API, `/metrics`, GoF `State` refactoring (PR `#81`).
* [x] Implemented Spec `07` — Vue 3 + Vite + TypeScript + Canvas dashboard (`dashboard/`) and `scripts/start-cluster.sh` (`D-028`).
