# Дорожная карта SpaceBattle Server (7 спецификаций)

> База: `121` `.cs` файл на `origin/*` (Fork A + Fork B @ 100%/100%) + дельта `01–05` (`D-010..D-026`) + платформенный слой `06` (`D-027`) + Vue 3 UI `07` (`D-028`). Архитектура и ловушки: [`docs/ARCHITECTURE.md`](ARCHITECTURE.md).

## 1. Граф зависимостей спецификаций (DAG)

```mermaid
flowchart LR
    S1["01-reconciliation-and-value-types.md (Day 0 Gate)"]
    S2["02-rules-and-scope-hot-reload.md (Track A)"]
    S3["03-server-endpoint-routing-and-step.md (Track B)"]
    S4["04-game-proxy-2proc-migration-and-snapshot.md (Track C)"]
    S5["05-gameplay-collisions-and-e2e.md (Integration)"]
    S6["06-auth-spectator-and-control-api.md (Auth + Spectator + Control API)"]
    S7["07-vue-dashboard-and-cluster.md (Vue 3 UI + Cluster Script)"]

    S1 --> S2
    S1 --> S3
    S1 --> S4
    S2 --> S5
    S3 --> S5
    S4 --> S5
    S5 --> S6
    S6 --> S6B["06b-state-if-refactoring.md (State/if Audit)"]
    S6 --> S7
```

## 2. Матрица распараллеливания команды (0 пересечений файлов)

| Спецификация (`docs/designs/`) | Трек / Владелец | Дельта-объём (ключевые артефакты) | Критерий готовности (DoD) |
| :--- | :--- | :--- | :--- |
| **`01-reconciliation-and-value-types.md`** | **Day 0 Gate** (Максим) | Merge Fork A (`b0f65b0`) + Fork B (`dd1fe75`), `D-001..D-009` + `D-010..D-018`, CI `SpaceBattle/`, `Angle` (`readonly struct`, `INV-8`) / `Vector` (`sealed class`, 0 LINQ) + `SnapshotCodecs`, производный `Velocity` (`[assembly: Dependency]`), общие Day-0 контракты `CommandDescription` + `IGameRouter`/`IGameReceiverTable` (развязка Track B/C без пересечений файлов). | `121+` файлов зелёные, `100%/100%`, `ooand-lint-gate` и `dotnet format` чисты. |
| **`02-rules-and-scope-hot-reload.md`** | **Track A** (Иван) | `SpaceBattle.Lib/{Rules,Scopes}/`: `game-rules.json`, детерминированный Кан `"A before B"` + кросс-экшн циклы, 4-уровневое дерево скоупов, `ProxyScopeFactory`, `ScopeParentHolder` (`Volatile`), `HotReloadGameBaseScopeCommand`, scoped `"Adapters.Assemblies"`, `ALC` плагины. | 2 файла правил дают разное поведение `Macro.Move`; hot-reload `.dll` переключает живые игры без рестарта и локов (`depth = 4`). |
| **`03-server-endpoint-routing-and-step.md`** | **Track B** (Дмитрий) | `SpaceBattle.Server/` + `SpaceBattle.Lib/Endpoint/`: тонкий `Program.Main` → `ServerBootstrap`, Kestrel WebSocket, $O(1)$ хеш-роутер (`IGameRouter`), полиморфная доставка поверх `IGameReceiverTable` и `CommandDescription` (из Spec `01`), `"Game.Step.Validate"`, `"Server.Ingress.Paused"`, outbound `Channel`, `/admin/shutdown` + `/admin/hot-reload`, 2 бенчмарка. | Loopback WebSocket и in-process бенчмарки дают $\ge 20\text{–}50\text{k}$ msg/s; `FakeWebSocket` + `Program.Main` 100%/100%. |
| **`04-game-proxy-2proc-migration-and-snapshot.md`** | **Track C** (Максим) | `SpaceBattle.Lib/{Transfer,Transactions}/`: `ITryCommandReceiver`, deadlock-free `GameProxy : ICommand, ICommandReceiver`, Stop-and-Serialize HTTP `/migrate/{start,import,forward}`, `"Game.Transfer.Quarantine"` (`2*T`), quiesced `ServerSnapshot`, фикс `"Game.Item.Create"` + tombstones + `TransactionalGameObjectRepository`/outbox + zero-alloc `TryGetValue`. | 2-процессная миграция без потери in-flight команд и deadlock; `ServerSnapshot` `shutdown & restore`; 2PC откатывает спавн и `Remove`. |
| **`05-gameplay-collisions-and-e2e.md`** | **Integration** (Все 3) | Актуализирована под `D-023..D-026`: `SpaceBattle.Lib/{Collisions,Gameplay}/` (`IMatchLifecycleState` `State`), `SpaceBattle.Server/Api/` (`StartAction`/`StopAction`/`Properties.Set`), `ServerRegisterController`, `SpaceBattle.Server/Transfer/`. | 0 правок старых команд (`INV-3`); E2E «Игрок 1 молчит → Игрок 2 уничтожает все корабли → победа» зелёный на 100%/100%. |
| **`06-auth-spectator-and-control-api.md`** | **Platform** | `HMACSHA256` Auth & роли (`Player`/`Spectator`/`Admin`), `IWebSocketSessionState` (`PlayerSessionState` / `SpectatorSessionState`), initial snapshot, `game_migrated`, `GET/POST /games`, `POST /games/from-text`, `POST /migrate/thread`, `GET /cluster/state`, `GET /metrics`, CORS (`D-027`). | 0 новых NuGet; opt-in `RequireAuth`; `100%/100%` Coverlet. |
| **`06b-state-if-refactoring.md`** | **Defense Refactor** | Точечный рефакторинг `if` в Specs `03`–`04` (`ServerThreadLoopCommand`, `GameQuantumState`, `GameProxy`, `TransferHttpRequestBuilder`, `ServerRegisterController`, `RegisterIoCDependencyEndpointGameBase`) на GoF `State` / словари (`D-029`, `ПЗ_7`). | 0 правок замороженных команд (`INV-3`); `100%/100%` Coverlet. |
| **`07-vue-dashboard-and-cluster.md`** | **UI (Design-only)** | Vue 3 + Vite + TS + Canvas в `dashboard/` (4 вкладки: Арена/Зритель, Кластер/Миграция, Аналитика/Метрики, Админка/Плагины) + `scripts/start-cluster.sh` (`D-028`). | Полная интерактивная демонстрация всех сценариев в браузере (реализуется после Specs `05`–`06`). |

## 3. Чеклист живых демонстраций на защите (`A1–A11`)

- [ ] **Демо 1 (Spec `01` + `05`):** Добавление новой команды (`BurnFuel` + `IFuelBurningObject` + `[assembly: Dependency]` `Velocity`) только новыми файлами (`git A`) с автогенерацией compile-once адаптера (`ПЗ_2:737`).
- [ ] **Демо 2 (Spec `02`):** Запуск двух игр одновременно с разными `game-rules.json` (`"CheckFuel before Move"` vs без топлива) + тест на цикл графа (`ПЗ_1:89`, `INV-4`).
- [ ] **Демо 3 (Spec `02`):** Hot-reload нового `.dll` плагина через `HotReloadGameBaseScopeCommand` (атомарный swap `ProxyScope`, `depth = 4`, без рестарта игр, `ПЗ_4:401`).
- [ ] **Демо 4 (Spec `03`):** WebSocket push состояния после тика, отброс устаревших `step`, $O(1)$ роутинг и локальный бенчмарк $\ge 20\text{–}50\text{k}$ msg/s (`ПЗ_3:113`, `ПЗ_5 03:32`).
- [ ] **Демо 5 (Spec `04`):** Живая миграция игры между потоками и между **двумя запущенными процессами** `SpaceBattle.Server` через `GameProxy : ICommand` + `2*T` карантин (тест взаимной миграции на ограниченных очередях — zero deadlock, zero overhead, `ПЗ_3:409`, `ПЗ_6 63:05`).
- [ ] **Демо 6 (Spec `04`):** Полный `ServerSnapshot` → остановка сервера (`/admin/shutdown`) → восстановление и продолжение партии (`ПЗ_5 09:30`).
- [ ] **Демо 7 (Spec `04` + `05`):** Откат 2PC-транзакции при сбое `MacroCommand` (нет эксплойта «выстрел/движение без ресурсов», `ПЗ_4:489`).
- [ ] **Демо 8 (Spec `05`):** Сквозной E2E-матч через `ScriptedProxyAgent` (Игрок 1 молчит → Игрок 2 побеждает, `ПЗ_6 69:05`).

## 4. Отложенный бэклог (Deferred Backlog — строго после сдачи `A1–A11`)

- Дополнительный геймплей Event Storming: `Refuel`, `MoveToPoint`, `Meteorites`, `Bonuses`.
- Бонус и инфраструктура: паттерн `Saga`, Zero-Downtime «горячая» миграция без паузы игры, `Nginx` Reverse Proxy перед кластером, дисковый кеш скомпилированных `.dll` адаптеров.
- *(Контексты 1/2/4 Event Storming — Auth/Roles, Lobby/Game Creation, Cluster Read Models/Metrics — перенесены в [`06-auth-spectator-and-control-api.md`](designs/06-auth-spectator-and-control-api.md); UI-дашборд — в [`07-vue-dashboard-and-cluster.md`](designs/07-vue-dashboard-and-cluster.md).)*
