# Мини-спецификация `06b`: Ревизия `if` и точечный рефакторинг ядра на GoF `State`

> **Статус:** Zero-Decision Mini-Spec (Defense-Readiness Refactoring)  
> **Связанные решения:** [`D-014`, `D-023`, `D-026`, `D-027`, `D-029`](../DECISIONS.md)  
> **Источник требований:** [`контекст/транскрипт ПЗ/ПЗ_7_паттерн_state.md`](../../контекст/транскрипт%20ПЗ/ПЗ_7_паттерн_state.md)  
> **Обязательные инварианты:** [`INV-1..INV-9`](../../.agents/rules/ooand-invariants.md), правила [`docs/ARCHITECTURE.md §5`](../ARCHITECTURE.md)

---

## 1. Цель и контекст
На лекции `ПЗ_7_паттерн_state.md` преподаватель прямо обозначил критерий проверки: каждый лишний `if` в доменной/управляющей логике — потенциальное замечание на защите, потому что вместо него должен стоять объект/состояние (`State` с методом `Next()` без параметров) или таблица переходов. При этом валидация границ и библиотечные вызовы вроде `Dictionary.TryGetValue` прямо разрешены (`ПЗ_7:45`).

Цель этой мини-спеки — провести точечный рефакторинг уже реализованных Specs `01`–`04` без переписывания парсеров и без нарушения `INV-3` (замороженных команд `origin/main`).

---

## 2. Классификация всех 233 `if` (базовый срез после Spec `04`)

Всего в продакшн-коде `SpaceBattle.Lib` (`137`) + `SpaceBattle.Server` (`96`) = **`233` `if`**.

### 2.1. Не трогаем (обосновано для защиты)
- **Валидация внешних границ и парсеры:** `GameRulesParserBuilder.cs` (`33`), `GameRulesTextBuilder.cs` (`13`), `TopologicalOrderBuilder.cs` (`11`), `ServerSnapshotBuilder.cs` / `ServerSnapshotSerializer.cs` (`11`), `AdapterSourceBuilder.cs` / `CommandFactorySourceBuilder.cs` / `GeneratedCodeCompiler.cs` (`11`), `Vector.cs` (`5`), `Angle.cs` (`3`).
- **Обёртки над BCL `Try*`:** `Dictionary.TryGetValue`, `ConcurrentQueue.TryDequeue`, `TryReceive`, `TryPeek` (прямо разрешено в `ПЗ_7:45`).
- **Замороженные команды `origin/main` под `INV-3`:** `CheckCollisionCommand.cs:27`, `AuthorizeCommand.cs:20`, `Game.cs:17,24`.

### 2.2. Приоритет 1 — Обязательный рефакторинг ядра (6 точек, ~13 `if` → GoF `State` + словари)

| # | Файл / строки | Было | Стало |
| :-: | :--- | :--- | :--- |
| **1** | `SpaceBattle.Lib/Server/ServerThreadLoopCommand.cs` (`L49, L54`) | `if (!_scheduler.HasReady)`, `if (_inboxTurn && _inbox.TryTake(...))` | `IThreadLoopState` (`InboxTurnLoopState` ↔ `SchedulerTurnLoopState`, метод `Next()` без параметров). |
| **2** | `SpaceBattle.Lib/Server/GameQuantumCommand.cs` (`L20, L33`) + `GameQuantumState.cs` (`L45`) | Проверки `IsDetached`, `IsIdle` | `IGameQuantumState` (`AttachedQuantumState` / `DetachedQuantumState` / `IdleQuantumState`). |
| **3** | `SpaceBattle.Server/Transfer/GameProxy.cs` (`L67, L75, L78, L98`) | Проверки `target == null`, `_quarantineElapsed`, `TryPeek` | `IGameProxyState` (`BufferingProxyState` → `DrainingProxyState` → `RetiredProxyState`). |
| **4** | `SpaceBattle.Server/Transfer/TransferHttpRequestBuilder.cs` (`L211, L216`) | `if/else if` по `MessageRoutingStatus` | `Dictionary<MessageRoutingStatus, ...>` диспетчеризация. |
| **5** | `SpaceBattle.Server/ServerRegisterController.cs` (`L97`) | `if (path != null)` в `Server.Admin.Shutdown` | Две отдельные IoC-стратегии: `Server.Admin.Shutdown.Immediate` и `Server.Admin.Shutdown.Snapshot`. |
| **6** | `SpaceBattle.Server/Api/Registration/RegisterIoCDependencyEndpointGameBase.cs` (`L41`) | `if (string.IsNullOrEmpty(message.PlayerId))` | Явная стратегия/политика авторизации в IoC. |

*(Примечание: `WebSocketMessageLoop.cs:182,186` уже переводится на `IWebSocketSessionState` и словарь статусов в Spec `06`.)*

### 2.3. Приоритет 2 — Опциональный рефакторинг (при наличии времени перед защитой)
- `SpaceBattle.Lib/Transactions/{TransactionalGameObjectRepository,GameTransactions,TransactionalGameItem,TransactionalCommandReceiver}.cs` (`~32` `if` на `_frames.Count == 0` / `IsActive`) → `ITransactionModeState` (`DirectModeState` ↔ `ActiveTransactionModeState`).

---

## 3. Инварианты и критерии приёмки
- `0` правок в замороженных доменных командах (`INV-3`).
- `0` комментариев, `0` `switch`, `0` `record` в продакшн-коде.
- Coverlet **`100.00%` line & branch** (`INV-8`).
- Все `466+` существующих тестов + новые юнит-тесты переходов `State` зелёные; `ooand-lint-gate.py` и `dotnet format --verify-no-changes` проходят с кодом `0`.

```bash
set -o pipefail
python3 .agents/hooks/ooand-lint-gate.py --check-all .
dotnet format SpaceBattle/SpaceBattle.sln --verify-no-changes
dotnet build SpaceBattle/SpaceBattle.sln --no-incremental
dotnet test SpaceBattle/SpaceBattle.sln --no-build --collect:"XPlat Code Coverage"
```

---

## 4. Шпаргалка ответов на защите по оставшимся `if`

| Категория | Почему оставлено | Ссылка |
| :--- | :--- | :--- |
| Парсеры JSON / CSV / DSL | Валидация внешних данных на границе системы | `AGENTS.md §2` |
| `TryGetValue` / `TryDequeue` / `TryReceive` | Библиотечный API .NET, прямо разрешённый преподавателем | `ПЗ_7_паттерн_state.md:45` |
| `CheckFuelCommand` / `CheckAmmoCommand` | Условие вынесено в отдельную команду внутри `MacroCommand` | `ПЗ_7_паттерн_state.md:46` |
| `CheckCollisionCommand`, `AuthorizeCommand`, `Game` | Замороженные классы `origin/main` (Open-Closed) | `INV-3` |
