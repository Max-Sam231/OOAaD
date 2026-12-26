# Спецификация `06`: Детерминированный Match Replay, Time-Travel Seek и «What-If» ветвление правил

* **Статус:** Zero-Decision Delta Spec (поверх Spec `01`–`04`)
* **Связанные решения (`docs/DECISIONS.md`):** `D-011`, `D-014`, `D-015`, `D-017`, `D-023`, `D-030`, `D-031`
* **Зависимости:** `GameSnapshot` v2 (`Spec 04`), `ITransactionParticipant` (`Spec 04`), `Game.Rules.{Parse,Apply}` & 4-уровневые скоупы (`Spec 02`), `InterpretMessageCommand` & MVC `ApiRouter` (`Spec 03`).
* **Инварианты:** `INV-1..INV-9` (0 `switch`, 0 `record`, 0 комментариев, 0 правок в существующих доменных командах, `100.00%` line & branch Coverlet).

---

## 1. Цели и границы

### 1.1. Цели
1. **Транзакционная запись партии (`TransactionalReplayRecorder : IMatchReplayRecording, ITransactionParticipant`):**
   * При подключении к игре через `"Replay.Start"` сохраняет стартовый `GameSnapshot` v2 (`InitialSnapshot`), регистрируется участником 2PC на `game.Transactions` и декорирует L4 `"Game.Message.Authorize"` командой `RecordMessageCommand` внутри `"Commands.InTransaction"`.
   * Команда попадает в журнал реплея **только** при внешнем `Commit()`; при ошибке авторизации, сбое `MacroCommand` или откате внешней транзакции — отбрасывается (`Rollback()`).
2. **Детерминированная перемотка (`"Replay.Seek"`, `POST /replay/seek`):**
   * Создаёт временный изолированный L4 `GameScope` (`parent = Server.Scope.Proxy`, `depth == 4`), восстанавливает `InitialSnapshot` (с опциональной подменой `rules_config` для сценария «What-If»), проигрывает записанные `CommandDescription` через `"Commands.InterpretMessage"` до целевого `toStep` (или до конца) и возвращает итоговый `GameSnapshot` v2.
3. **Ветвление живой партии (`"Replay.Branch"`, `POST /replay/branch`):**
   * Перематывает реплей до `toStep` (с опциональной подменой `rules_config`), создаёт новую живую игру с новым `new_game_id` на рабочем потоке через `"Game.Restore"` и сразу подключает к ней запись реплея.
4. **Компактный JSON-формат (`.replay.json`) и HTTP MVC API (`ReplayController`):**
   * `GET /replay/{gameId}` — потокобезопасный экспорт `MatchReplay` в JSON (`200` / `404`).
   * `POST /replay/seek` — перемотка реплея в JSON (`200` / `400`).
   * `POST /replay/branch` — запуск ветки живой партии (`200` / `400` / `409` / `503`).
   * Автоматическое обнаружение через `ApiRouter` (`D-023`) — **0 правок** в `ApiRouter.cs`, `ServerBootstrap.cs`, `Game.cs`, `InterpretMessageCommand.cs` и доменных командах (`INV-3`).

### 1.2. Non-Goals
* Хранение реплеев во внешней БД (используется in-memory `IMatchReplayRegistry` + переносимый JSON).
* Недетерминированные генераторы случайных чисел в реплее.

---

## 2. Контракты и IoC-ключи

### 2.1. JSON-схема `MatchReplay` (`schema_version = 1`)
```json
{
  "schema_version": 1,
  "initial_snapshot": { "...GameSnapshot v2..." },
  "commands": [
    {
      "id": "cmd-1",
      "game_id": "game-42",
      "player_id": "player-1",
      "type": "Macro.Move",
      "game_item_id": 1,
      "step": 0
    }
  ]
}
```

### 2.2. Матрица `IoC`-ключей (L2A `serverScope`)
| `IoC`-ключ | Аргументы | Возврат | Назначение |
| :--- | :--- | :--- | :--- |
| `"Server.Replays"` | `()` | `IMatchReplayRegistry` | Потокобезопасный реестр `gameId → IMatchReplayRecording` |
| `"Replay.Start"` | `(TransferableGame game)` | `ICommand` | Снимает `InitialSnapshot`, подключает `TransactionalReplayRecorder` в `game.Scope` и регистрирует в `"Server.Replays"` |
| `"Replay.Seek"` | `(MatchReplay replay[, long? toStep, string? rulesConfigOverride])` | `GameSnapshot` | Детерминированный прогон реплея в изолированном L4 `GameScope` до `toStep` |
| `"Replay.Branch"` | `(MatchReplay replay, string newGameId[, long? toStep, string? rulesConfigOverride])` | `TransferableGame` | Создаёт новую живую игру из состояния на шаге `toStep` (с опциональными новыми правилами) |
| `"Replay.Frames"` | `(MatchReplay replay[, long? toStep, string? rulesConfigOverride])` | `ReplayFramesResponse` | За один детерминированный прогон возвращает раскадровку всех шагов `0..toStep` (`ReplayFrame[]`) для визуального плеера |
| `"Replay.Demo"` | `()` | `MatchReplay` | Собирает детерминированный 3-корабельный 16-шаговый демо-реплей (`"demo-match"`, `Macro.Move`/`Rotate`/`TurnAndBurn`) и регистрирует его в `"Server.Replays"` |

### 2.3. Интерактивный плеер (`D-031`)
* `POST /replay/frames` — тело `ReplaySeekRequest` → `ReplayFramesResponse` (`frames: [{ step, command, snapshot }]`), `200` / `400`.
* `POST /replay/demo` — вызывает `"Replay.Demo"`, собирая детерминированный 3-корабельный 16-шаговый демо-матч (`demo-match`, 2 фракции `alpha`/`nova`, действия `Macro.Move`, `Macro.Rotate`, `Macro.TurnAndBurn`), регистрирует его в `"Server.Replays"` и возвращает `MatchReplay` JSON (`200`).
* `GET /replay/viewer` — отдаёт встроенный самодостаточный HTML5 Canvas плеер (`SpaceBattle.Server/Assets/replay-viewer.html`): 60 FPS интерполяция `Position`/`Angle`, хвосты траекторий, Play/Pause/Step/Speed (`0.5x..4x`), таймлайн-ползунок, лента команд, загрузка по `gameId` / `.replay.json` / 1-клик Demo, и интерактивный режим **What-If** (`POST /replay/frames` с `rules_config_override` + `POST /replay/branch`).

---

## 3. План файлов (`Create` / `Modify`)

| Действие | Файл | Назначение |
| :-: | :--- | :--- |
| `Create` | `SpaceBattle.Server/Replay/IMatchReplayRecording.cs` | `-ing` интерфейс записи матча (`InitialSnapshot`, `RecordedCommands`, `Record`, `BuildReplay`) |
| `Create` | `SpaceBattle.Server/Replay/IMatchReplayRegistry.cs` | Интерфейс потокобезопасного реестра реплеев (`Register`, `TryGet`, `Unregister`) |
| `Create` | `SpaceBattle.Server/Replay/MatchReplayRegistry.cs` | Реализация `IMatchReplayRegistry` на `ConcurrentDictionary` |
| `Create` | `SpaceBattle.Server/Replay/MatchReplayDtos.cs` | Plain `sealed class` DTO: `MatchReplay`, `ReplaySeekRequest`, `ReplayBranchRequest`, `ReplayFrame`, `ReplayFramesResponse` |
| `Create` | `SpaceBattle.Server/Replay/MatchReplaySerializer.cs` | Сериализация и валидация `MatchReplay` и `ReplayFramesResponse` через `SnapshotSerializerOptionsBuilder.Default` |
| `Create` | `SpaceBattle.Server/Replay/TransactionalReplayRecorder.cs` | `IMatchReplayRecording, ITransactionParticipant`: 2PC-фреймы + `lock` для безопасного чтения из HTTP |
| `Create` | `SpaceBattle.Server/Replay/RecordMessageCommand.cs` | OCP-декоратор `ICommand`: исполняет `_inner` и записывает `CommandDescription` в `_recorder` |
| `Create` | `SpaceBattle.Server/Replay/MatchReplayBuilder.cs` | *(Infra `Builder`)* `Build`, `AttachToGame`, `ReplayToSnapshot`, `ReplayToFrames` (L4 `GameScope`), `CreateDemoReplay`, `BranchToLiveGame` |
| `Create` | `SpaceBattle.Server/Replay/RegisterIoCDependencyReplay.cs` | *(Infra `Register`)* Регистрирует `"Server.Replays"`, `"Replay.Start"`, `"Replay.Seek"`, `"Replay.Branch"`, `"Replay.Frames"`, `"Replay.Demo"` |
| `Create` | `SpaceBattle.Server/Api/ReplayEndpointBuilder.cs` | *(Infra `Builder`)* HTTP-обработчики `ReadViewerHtml`, `ExecuteDemo`, `ExecuteFrames`, `ExecuteGetReplay`, `ExecuteSeek`, `ExecuteBranch` |
| `Create` | `SpaceBattle.Server/Api/Controllers/ReplayController.cs` | MVC-контроллер `GET /replay/viewer`, `GET /replay/{gameId}`, `POST /replay/{demo,frames,seek,branch}` |
| `Create` | `SpaceBattle.Server/Assets/replay-viewer.html` | Самодостаточный HTML5 Canvas плеер реплеев (60 FPS, таймлайн, What-If, Demo) |
| `Modify` | `SpaceBattle.Server/SpaceBattle.Server.csproj` | Копирование `Assets/replay-viewer.html` в выходной каталог сборки |
| `Modify` | `SpaceBattle.Server/ServerRegisterController.cs` | Добавляет 1 строку `new RegisterIoCDependencyReplay().Execute();` в L2A `serverScope` |
| `Modify` | `SpaceBattle.Tests/ServerTests/ApiRouterTests.cs` | Проверяет 13 маршрутов MVC (включая `/replay/viewer`, `/replay/{gameId}`, `/replay/{demo,frames,seek,branch}`) |
| `Create` | `SpaceBattle.Tests/ReplayTests/MatchReplayTests.cs` | Полный набор xUnit-тестов на 100.00% line & branch coverage |

---

## 4. План тестирования (`100.00%` Line & Branch)
1. **2PC-изоляция записи (`TransactionalReplayRecorder` + `RecordMessageCommand`):**
   * Запись без транзакции, одиночный `Commit`, `Rollback`, вложенные транзакции (`inner Commit` + `outer Rollback` и `inner Commit` + `outer Commit`).
   * В живой игре: успешный ход записывается, ошибка авторизации (чужой `PlayerId`) и сбой команды внутри `MacroCommand` (откат 2PC) **не** попадают в реплей.
2. **Сериализация и валидация (`MatchReplaySerializer`):**
   * Round-trip `.replay.json` с `Vector`, `Angle`, `Int32`, `String`, `Args`; невалидный JSON, `null`, неверный `schema_version`, битый `initial_snapshot`, `commands == null`, элемент `null` или пустой `type`.
3. **Детерминированный `Replay.Seek` & «What-If»:**
   * Итоговое состояние `Replay.Seek(replay)` побитово совпадает с живым матчем; `toStep = 0` возвращает стартовое состояние; `toStep = 1` возвращает промежуточное состояние; `toStep < InitialSnapshot.CurrentStep` бросает `ArgumentOutOfRangeException`.
   * «What-If» `rulesConfigOverride` (например, другая последовательность `Macro.Move` или дополнительные шаги) меняет итоговое состояние при проигрывании тех же команд.
   * Поддержка как `rules_config` (JSON), так и именованных `"Game.Rules.<name>"` + сохранение несериализуемых свойств.
4. **Живое ветвление (`Replay.Branch`) и HTTP MVC (`ReplayController`):**
   * `GET /replay/{gameId}` (`200`, `404`), `POST /replay/seek` (`200`, `400` на битый JSON / пустой `replay_json` / битый реплей / невалидный `to_step`), `POST /replay/branch` (`200` + продолжение игры через роутер, `400`, `409` при дубликате `new_game_id`, `503` при полном inbox целевого потока).
