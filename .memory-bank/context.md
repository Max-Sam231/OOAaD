# SpaceBattle (OOAnD) — Memory Bank Context

## 1. Project Overview & Team
Server-side space-combat game engine for the Object-Oriented Analysis and Design course (2nd semester). Game rules, entity types, composite actions, and atomic operation order (`CheckFuel before Move`) are declared in JSON rules and assembled dynamically inside `IoC` scopes (`INV-1..INV-9`).

* **Team:** Maxim Maryutin, Ivan Chvalyuk, Dmitry Zyuzin.
* **Stack:** C# / `.NET 10` (`SpaceBattle/SpaceBattle.sln`: `SpaceBattle.Lib`, `SpaceBattle.Server`, `SpaceBattle.Tests`), xUnit, NSubstitute, Coverlet (**mandatory threshold: `100%` line and `100%` branch**).

## 2. Closed Binary Contracts (`SpaceBattle/Common/`)
Binaries are carried over from the course base package without decompilation or modification:

* **`Common/core.dll` (`namespace App`):**
  * `public interface ICommand { void Execute(); }`
  * `public static class Ioc { public static T Resolve<T>(string dependency, params object[] args); }`
  * Base container strategy update key: `"Update Ioc Resolve Dependency Strategy"`.
* **`Common/scopes.dll` (`namespace App.Scopes`):**
  * `public class InitCommand : ICommand` — one-time initialization of the root scope tree (`new InitCommand().Execute()`).
  * Scope & registration keys:
    * `"IoC.Register"` — `(string key, Func<object[], object> strategy)` → `ICommand`
    * `"IoC.Scope.Create"` — `(object? parentScope)` → `object` (new scope)
    * `"IoC.Scope.Create.Empty"` → `object`
    * `"IoC.Scope.Current"` → `object` (current thread/context scope)
    * `"IoC.Scope.Current.Set"` — `(object scope)` → `ICommand`
    * `"IoC.Scope.Current.Clear"` → `ICommand`
    * `"IoC.Scope.Parent"` → `object`

## 3. Current Modules & IoC Keys (`SpaceBattle/`)
* **Value types:** `Vector` (`sealed class`, defensive array clone, 0 LINQ, `Dimension`), `Angle` (`readonly struct`, per-instance `Denominator`, default `8`, overflow-safe `+`, zero static state per `INV-8`) (`SpaceBattle.Lib/Struct/`).
* **Operation interfaces (`-ing`):** `IMovingObject`, `IRotatingObject`, `ICollidingObject`, `ICommandInjecting`, `IShootingObject`, `ICommandReceiver`, `ITorpedoMovementProvider`, `IReadOnlyGameObjectRepository`, `IWritableGameObjectRepository`.
* **Derived property strategy (`SpaceBattle.Lib/Adapters/`, `D-010`):** `VelocityFromAngleAndSpeedStrategy` registers `[assembly: Dependency(typeof(IMovingObject), "Velocity", typeof(VelocityFromAngleAndSpeedStrategy), "Resolve")]`, computing `Vector` from `(Angle, Speed)` with `MidpointRounding.AwayFromZero`.
* **Day-0 Endpoint contracts (`SpaceBattle.Lib/Endpoint/`, `D-010`, `D-018`, `D-021`):** `MessageRoutingStatus` (`Accepted`, `GameNotFound`, `QueueFull`), `IGameEndpointRoute`, `IGameRouter`, `IGameReceiverRegistry` (renamed from `IGameReceiverTable` per `D-021`), plus extended `CommandDescription` (`GameId`, `PlayerId`, `Step`, nullable `Args?` omitted when null).
* **Commands & Game loop:** `MoveCommand`, `RotateCommand`, `ShootCommand`, `MacroCommand`, `AuthorizeCommand`, `CheckCollisionCommand`, `CommandInjectableCommand`, `SendCommand`, `Game`, `InSeparateScopeCommand`, `GameObjectRepository`, `RegisterIoCDependency*`.
* **IoC keys registered by `SpaceBattle.Lib` (`RegisterIoCDependency*` commands):**
  * `"Commands.Move"` (obj → `MoveCommand` via `"Adapters.IMovingObject"`), `"Commands.Rotate"` (via `"Adapters.IRotatingObject"`), `"Commands.Shoot"` (via `"Adapters.IShootingObject"`).
  * `"Commands.Torpedo.Move"` (`ITorpedoMovementProvider` → `MoveTorpedoCommand`; looks the torpedo up in `"Game.Repository.ReadOnly"`, then resolves `"Commands.Move"`).
  * `"Commands.Macro"` (`IEnumerable<ICommand>` → `MacroCommand`), `"Macro.Move"` / `"Macro.Rotate"` (`CreateMacroCommandStrategy`: reads command names from `"Specs.Move"` / `"Specs.Rotate"`, resolves each, wraps in `"Commands.Macro"`).
  * `"Commands.Send"` (→ `SendCommand`; args converted via `"Adapters.ICommand"` and `"Adapters.ICommandReceiver"`), `"Commands.CommandInjectable"` (→ `CommandInjectableCommand`).
  * `"Commands.Authorize"` (`(ICommand, subject, objectOwner)` → `AuthorizeCommand`; throws `InvalidOperationException` when subject ≠ owner).
  * `"Actions.Start"` (order dict with `"Receiver"`, `"Target"` → injectable sent to receiver), `"Actions.Stop"` (order dict with `"Injectable"` → injects `"Commands.Empty"`).
  * `"Game.Repository.ReadOnly"` / `"Game.Repository.Writable"` (one shared `GameObjectRepository`, objects are `IDictionary<string, object>` keyed by `int` id).
* **IoC keys resolved by `SpaceBattle.Lib` but registered nowhere in it (tests stub them; a real composition root does not exist yet):** `"Adapters.IMovingObject"`, `"Adapters.IRotatingObject"`, `"Adapters.IShootingObject"` (now obtainable via `RegisterIoCDependencyAdapter`, but nothing calls it outside tests), `"Adapters.ICommand"`, `"Adapters.ICommandReceiver"`, `"Commands.Empty"`, `"Specs.<Name>"`, `"Game.Collision.Check"` (`dx, dy, ddx, ddy` → `bool`), `"Game.Collision.Event"`, `"Game.Loop.CanContinue"`, `"Game.Loop.Idle"`, `"Exception.Handle"` (`(command, exception)` → `ICommand`).
* **Game loop:** `Game : ICommand, ICommandReceiver` owns a private `ConcurrentQueue<ICommand>`; `Execute()` loops while `"Game.Loop.CanContinue"`, runs one dequeued command per iteration, routes exceptions to `"Exception.Handle"`, runs `"Game.Loop.Idle"` on an empty queue. Scope switching is external: `InSeparateScopeCommand(targetScope, innerCommand)` sets the scope and restores the previous one in `finally`.
* **Adapter code generation (`SpaceBattle.Lib/Adapters/`, `D-003`, spec `docs/designs/adapter-codegen.md`):**
  * `new RegisterIoCDependencyAdapterFactory().Execute()` registers `"Adapters.Factory"` (`Type` → `IAdapterFactory`, built by `AdapterSourceBuilder` + Roslyn `GeneratedCodeCompiler`, cached per interface type inside the strategy).
  * `new RegisterIoCDependencyAdapter(typeof(I)).Execute()` registers `"Adapters.<I.Name>"` (game item → adapter) plus per-property keys `"<I.FullName>.<Property>"` (getter) and `"<I.FullName>.<Property>.Set"` (setter, returns `ICommand`). Key rules live only in `AdapterDependencyNaming`.
  * Standard property = read/write the dictionary entry named like the property. Non-standard getter = `[assembly: Dependency(typeof(I), "Property", typeof(Utility), "StaticMethod")]`, method signature `static object M(object[] args)`.
  * `new RegisterIoCDependencyCommandWithAdapter("Commands.X", typeof(XCommand)).Execute()` registers a command whose single constructor parameter is an interface; it does not register the adapter itself. It goes through a generated command factory (`D-008`): `new RegisterIoCDependencyCommandFactory().Execute()` registers `"Commands.Factory"` (command `Type` → `ICommandFactory`, compiled once per type from template `CommandFactory.txt`, key `"Adapters.Template.CommandFactory"`) and must be executed after `RegisterIoCDependencyAdapterFactory`, which registers the templates. `GeneratedCodeCompiler.Compile<T>` compiles both adapter and command factories.
  * Only property-only interfaces are supported. NuGet: `Microsoft.CodeAnalysis.CSharp` 4.12.0.
  * Generated source comes from text templates (`D-007`, `D-009`): `SpaceBattle.Lib/Adapters/Templates/AdapterClass.txt`, `AdapterSetter.txt`, `CommandFactory.txt` with `{{Name}}` placeholders (copied next to the assembly), plus built-in property and getter fragments in `RegisterIoCDependencyAdapterTemplates`. Registered as `"Adapters.Template.Class"`, `".Property"`, `".Getter"`, `".Setter"`, `".CommandFactory"`; `RegisterIoCDependencyAdapterFactory` runs it first.
* **Server thread and game scheduling (`SpaceBattle.Lib/Server/`, `D-004`, spec `docs/designs/server-thread-queues.md`):**
  * `new RegisterIoCDependencyServerThread().Execute()` registers `"Server.Thread.Create"` (→ `ServerThread`: `Receive` is the only thread-safe entry, `Start()`, `Join(timeout)`; its body runs in the scope current at creation), `"Server.Thread.Stop.Hard"` / `"Server.Thread.Stop.Soft"` (`ServerThread` → `ICommand` that posts the stop into that thread's inbox).
  * `new RegisterIoCDependencyGameCreate().Execute()` registers `"Game.Create"` (`ServerThread`, `int` command limit → `ICommandReceiver`). Each game gets its own scope (child of the scope current at creation) holding `"Game.Loop.CanContinue"` and `"Game.Loop.Idle"` backed by `GameQuantumState`; `Game` itself is unchanged.
  * Loop (`ServerThreadLoopCommand`): no ready game → block on the inbox; otherwise alternate one inbox command and one game turn. A turn runs at most the limit of commands; a game with an empty queue leaves the ready set until `SchedulingCommandReceiver.Receive` is called.
  * Threading rule: the receiver returned by `"Game.Create"` is safe to call from any thread (it posts to the thread's inbox). The scheduler, game queues and game scopes are used only on the server thread. To register rules in a game scope, deliver the registering command to the game.
  * `"Exception.Handle"` must be registered in the scope the thread is created in before `Start()`; if it is missing or throws, the process terminates.
* **Game snapshot and transfer (`SpaceBattle.Lib/Transfer/`, `D-005`, spec `docs/designs/game-transfer.md`):**
  * `new RegisterIoCDependencySnapshotCodecs().Execute()` registers `"Snapshot.Codecs"` (`SnapshotValueCodecs` for `Int32`, `String`, `Vector`, `Angle`, keyed by the full type name; a `null` or a value of any other type is skipped when saving).
  * `new RegisterIoCDependencyTransferableGame().Execute()` registers `"Game.Create.Transferable"` (`ServerThread`, command limit, rule set name → `TransferableGame`), `"Game.Command.Send"` (`TransferableGame`, IoC key of the command, game item id → `ICommand`), `"Game.Transfer"` (`TransferableGame`, target `ServerThread` → `ICommand`), `"Game.Restore"` (snapshot JSON, `ServerThread` → `TransferableGame`).
  * A rule set is an IoC key `"Game.Rules.<name>"` returning an `ICommand` that registers the game's rules and creates its items in the current (game) scope. It runs again on restore; restored values are then merged into the items it created, so non-serializable values come from the rules; items the rules created that are absent from the snapshot are removed.
  * Constraints: every thread a game has lived on must stay running, because old handles forward through it; server threads involved in a transfer must be created from the same scope.
  * A transferable game has its own `EnumerableGameObjectRepository` under `"Game.Repository.ReadOnly"` / `"Game.Repository.Writable"` in the game scope. Only commands sent through `"Game.Command.Send"` are journaled and survive a transfer; each is resolved again as `Ioc.Resolve<ICommand>(type, item)` when it executes.
  * Snapshot JSON: `{"rules", "command_limit", "items": {id: {property: {"type", "value"}}}, "commands": [{"id", "type", "game_item_id"}]}`. Transfer currently works between server threads of one process; the JSON string is the intended payload for a future cross-process channel.
  * `Vector.Dimension` was added for the codec.
* **Transactions (`SpaceBattle.Lib/Transactions/`, `D-006`, spec `docs/designs/game-transactions.md`):**
  * `new RegisterIoCDependencyTransactions().Execute()`, run in a game scope, registers `"Game.Transactions"` (the game's `GameTransactions`), `"Game.Item.Transactional"` (dictionary -> `TransactionalGameItem`), `"Commands.InTransaction"` (`ICommand` -> `InTransactionCommand`).
  * Inside `InTransactionCommand` writes to transactional items go to a journal; commit of the outermost transaction applies them, an exception rolls back and is rethrown. Transactions nest; they never run concurrently because a game is single-threaded.
  * `TransactionalGameItem` is an `IDictionary<string, object>`, so commands, adapters and `MacroCommand` are unchanged. `Remove` and `Clear` throw `NotSupportedException` while a transaction is open. Only writes to transactional items are undone, not sent commands or repository changes.
* **Declarative JSON rules (`SpaceBattle.Lib/Rules/`, `D-011`, `D-018`, `D-019`, spec `docs/designs/02-rules-and-scope-hot-reload.md`):**
  * `RegisterIoCDependencyGameRules` registers in L2B `GameBaseScope_vN`: `"Game.Rules.Parse"` (`json` → `GameRulesConfig`), `"Game.Rules.Apply"` (`config` → `RegisterGameRulesCommand`), `"Game.Rules.RegisterNamed"` (`(ruleName, json)` → registers `"Game.Rules.<name>"`), plus L4-overridable defaults `"Game.Item.Create"`, `"Game.Entity.Template.Resolve"`, `"Game.Victory.TargetType"` (`"Ship"`), `"Commands.InTransaction"` (pass-through), `"Game.State.Reindex"` (`"Commands.Empty"`).
  * `GameRulesParserBuilder` + `TopologicalOrderBuilder` parse `game-rules.json` (`version`, `entities`, `actions`, optional `victory_target`, `templates`, `collisions`) via `System.Text.Json` with cloned `JsonElement`s, duplicate-key rejection, `CompareOrdinal` collision-pair normalization, deterministic `SortedSet<int>` Kahn sort for `"A before B"`, and cross-action `"Macro.<X>"` cycle detection.
  * `RegisterGameRulesCommand` registers in L4 `GameScope`: `"Game.Rules.Version"`, `"Game.Rules.Config"`, optional `"Game.Victory.TargetType"`, `"Specs.<action>"`, `"Macro.<action>"` (via untouched `CreateMacroCommandStrategy` + `"Commands.InTransaction"`), `"Game.Entity.Template.<type>"` / `"Game.Entity.Template.Resolve"` (lazy `"Snapshot.Codecs"` resolution across hot-reload), `"Game.Collision.Handle.<A>.<B>"`, initial entities via `"Game.Item.Create"`, and calls `"Game.State.Reindex"`.
* **4-level scope tree & lock-free plugin hot-reload (`SpaceBattle.Lib/Scopes/`, `D-012`, `D-020`, spec `docs/designs/02-rules-and-scope-hot-reload.md`):**
  * `RegisterIoCDependencyScopeHierarchy(rootScope, baseInitializer)` runs in per-server L2A `serverScope` (never polluting L1 `RootScope`), registering `"Server.Scope.{Root,Holder,Proxy}"`, `"Scopes.Base.{Initializer,Build}"`, `"Scopes.Plugins.Load"`, `"Scopes.Game.Create"`, `"Scopes.HotReload"`, `"Game.Create.Scoped"`. Game lookup depth is strictly 4 (`GameScope → ProxyScope → GameBaseScope_vN → RootScope`).
  * `ProxyScopeFactory` bypasses `scopes.dll` Catch-22 (`IoC.Scope.Create.Empty` + direct `"IoC.Scope.Parent"` → `holder.Current`); `ScopeParentHolder` swaps `GameBaseScope_vN` lock-free via `Volatile.Read/Write`.
  * `PluginLoaderFactory` loads `*.dll` via collectible `AssemblyLoadContext` (`LoadFromStream`, two-pass load then discover `Register* : ICommand`), `GameBaseScopeBuilder` allows plugin overrides of built-in L2B keys via temporary upsert `"IoC.Register"` removed in `finally`, and `GeneratedCodeCompiler`/`RegisterIoCDependencyAdapterFactory`/`RegisterIoCDependencyCommandFactory`/`RegisterIoCDependencyAdapter` isolate per-version `"Adapters.Assemblies"` and compile into the target type's `ALC`.
* **Snapshot codecs (`SpaceBattle.Lib/Transfer/`):** `RegisterIoCDependencySnapshotCodecs` serializes per-instance `Angle.Denominator` and uses a `for` loop (0 LINQ) for `Vector`. `SendCommand` validates non-null `command` and `receiver` in its constructor.
* **Endpoint routing, step validation & Kestrel WebSocket host (`SpaceBattle.Lib/Endpoint/`, `SpaceBattle.Server/`, `D-013`, `D-019`, `D-020`, `D-021`, spec `docs/designs/03-server-endpoint-routing-and-step.md`):**
  * L2A (`RegisterIoCDependencyEndpoint`): `"Server.Router"` (`GameRouter`), `"Server.Ingress.Paused"`, `"Server.Thread.TryEnqueue"`, `"Endpoint.Message.Decoder"` (`CommandMessageFactory`), `"Endpoint.Route.Create"` (`ThreadGameEndpointRoute`), `"Endpoint.Target.Local.Create"` (`LocalEndpointGameSending` deferring `"Commands.InterpretMessage"` into `GameScope`).
  * L2B (`RegisterIoCDependencyEndpointGameBase`): `"Exception.Handle"`, `"Server.Connections"` (`GameConnectionRegistry`), `"Commands.InterpretMessage"`, `"Game.Item.Owner"`, `"Game.Message.{Authorize,Command}"`, `"Game.State.{Serialize,Broadcast}"`. L4 (`RegisterIoCDependencyGameStep`): `"Game.Step.{State,Current,Validate,Advance}"`.
  * `SpaceBattle.Server`: expression-bodied `Program.Main` → `ServerBootstrap` (isolated L2A `serverScope` + L2B `GameBaseScope_vN` at `depth == 4`, `--plugins-dir`, direct `/health`, `/ws`, `/admin/shutdown`, `/admin/hot-reload`), `WebSocketMessageLoop` (`maxMessageBytes + 1`, `Close` mid-fragment, linked CTS, `finally` cleanup), `ChannelClientMessageSending`, `ServerExceptionRecording`.
* **Not in `SpaceBattle.Lib` yet (Specs `04`–`05` in `docs/designs/`):** deadlock-free `GameProxy`, 2-process migration, `ServerSnapshot`, and full 2PC transactions (`04`), collision matrix + fuel/destroy/victory gameplay + E2E (`05`).

## 4. Harness & Status
* Architectural invariants (`INV-1..INV-9`): [`.agents/rules/ooand-invariants.md`](../.agents/rules/ooand-invariants.md) (`always_on`).
* Workflow: `docs/DECISIONS.md` (`egm-brainstorm`) → `docs/designs/<slug>.md` (`egm-draft`/`egm-review`/`egm-resolve`) → TDD (`csharp-developer`) → `adversarial-skeptic` + `spec-review` (`code-reviewer-qa`).
* Unmerged legacy feature branches preserved on remote for manual triage (all predate the `-ing` renames of `D-002`):
  * `origin/feature/5lab` (PR #65) — Roslyn adapter codegen (`AdapterCodeGenerator`, `AdapterCompiler`, `AutoRegisterCommandDependency`, `AdapterAttribute`). Violates `INV-6`: `Activator.CreateInstance` runs on every resolve, no compile-once cache, uses `[Adapter]` instead of `[Dependency]`. Generated property keys: `"<Interface>:<Property>.Get"` / `".Set"`.
  * `origin/feature/4lab_3` (PR #64) — `CheckSectorCollisionsCommand`, `UpdateSectorCommand`, `"Commands.MoveWithCollision"` registration.
  * `origin/feature/IsCollision`, `origin/feature/collision-data-processor` — `QuadrantCollisionDetector` + 1000-object dataset; no open PR.
* Harness merged into `main` on 2026-11-13 (PR #67). `.agents/hooks.json` uses tool names of another agent runtime (`run_command`, `replace_file_content`); under Claude Code the gates do not fire automatically — run them by hand (commands in `README.md`).
* `main` is protected by ruleset `auto merge`: changes only via PR, 0 required approvals, required check `build-test-coverage` (strict).
* Verified 2026-11-27 on `feature/spec-03-server-endpoint` (Spec `03`): 383 tests pass, `100%` line (`2841/2841`) / `100%` branch (`660/660`) incl. `SpaceBattle.Server/Program.cs`, `ooand-lint-gate --check-all` 0 errors / 0 warnings, `dotnet format --verify-no-changes` clean, `spec-review` (`code-reviewer-qa`) `CLEAN`.
* [x] Archived 1st-semester `main` to `archive` and deployed team harness in `main` (`D-001`).
* [x] Remediated `ooand-lint-gate` & `dotnet format` violations in `SpaceBattle/` (`D-002`, `docs/designs/linter-compliance-cleanup.md`).
* [x] Reconciled Fork A (`b0f65b0`) + Fork B (`dd1fe75`) + `docs/*` (`D-001..D-021`) and completed Day-0 Spec `01` (`docs/designs/01-reconciliation-and-value-types.md`, PR `#74`).
* [x] Implemented Track A Spec `02` — declarative JSON rules, deterministic Kahn `"A before B"` `MacroCommand`, 4-level scope tree, and lock-free plugin hot-reload (`docs/designs/02-rules-and-scope-hot-reload.md`, PR `#75`).
* [x] Implemented Track B Spec `03` — `SpaceBattle.Server` Kestrel WebSocket host, $O(1)$ routing, non-blocking step validation, and throughput benchmarks (`docs/designs/03-server-endpoint-routing-and-step.md`).
