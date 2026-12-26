# Спецификация `06`: HMAC-авторизация и роли, Spectator Mode (`State`), Control API игр/кластера и lock-free метрики

> **Статус:** Zero-Decision Delta Spec (Platform Layer — Auth, Spectator, Control API, Metrics)  
> **Связанные решения:** [`D-013`, `D-022`, `D-023`, `D-024`, `D-025`, `D-027`](../DECISIONS.md)  
> **Зависимости (DAG):** `03-server-endpoint-routing-and-step.md`, `04-game-proxy-2proc-migration-and-snapshot.md`, `05-gameplay-collisions-and-e2e.md`  
> **Обязательные инварианты:** [`INV-1..INV-9`](../../.agents/rules/ooand-invariants.md), правила [`docs/ARCHITECTURE.md §5`](../ARCHITECTURE.md)

---

## 1. Контекст, цели и границы (`Goals` / `Non-Goals`)

### 1.1. Цели
Закрыть оставшиеся контексты Event Storming (Контекст 1 `Registration/Auth/Roles`, Контекст 2 `Lobby/Game Creation`, Контекст 4 `Cluster Read Models/Metrics`) и режим зрителя в реальном времени без добавления сторонних NuGet-пакетов и без нарушения обратной совместимости с тестами/бенчмарками Specs `03`–`05`:
1. **Auth & Roles (`0` внешних NuGet):** регистрация, логин, выдача и проверка подписанных `HMACSHA256`-токенов, роли `Player`, `Spectator`, `Admin`, управление списком пользователей и подключение новых администраторов.
2. **Spectator Mode на GoF `State` (`ПЗ_7_паттерн_state.md`):** подключение к любой живой игре в режиме зрителя (или игрока) через WebSocket с мгновенной отправкой начального снимка состояния (`initial state`), запретом входящих команд для зрителя без `if (isSpectator)` и уведомлением `game_migrated` при переезде игры на другую ноду.
3. **Game & Cluster Control API (OCP `INV-3`):**
   - `GET /games`, `GET /games/{gameId}`, `POST /games` (JSON rules), `POST /games/from-text` (русский 4-строчный DSL через `"Game.Rules.TextToJson"`).
   - `POST /migrate/thread` (перенос игры между рабочими потоками `ServerThread` внутри ноды поверх существующего `"Game.Transfer"`).
   - `GET /cluster/state` (снимок ноды, версии `GameBaseScope_vN`, потоков, глубин очередей, игр и последних ошибок).
   - `GET /metrics` (Prometheus text exposition format поверх атомарных `Interlocked`-счётчиков `ServerMetrics`).
   - Настраиваемый CORS в `ApiRouter` для будущего Vue-дашборда (Spec `07`).

### 1.2. Явные границы (`Non-Goals`)
- AI-автопилот при отключении игрока (`docs/IDEAS.md #3`) — **отклонён** пользователем.
- Внешняя БД (PostgreSQL/SQLite) и сторонние JWT-библиотеки — не добавляются.
- Vue 3 UI-дашборд и `scripts/start-cluster.sh` — вынесены в отдельную [`docs/designs/07-vue-dashboard-and-cluster.md`](07-vue-dashboard-and-cluster.md).
- `ServerOptions.RequireAuth` по умолчанию `false`, чтобы существующие тесты/бенчмарки Specs `03`–`05` не ломались; включается флагом `--require-auth`.

---

## 2. Архитектура и контракты (`INV-1..INV-9`, 0 `switch`, 0 `record`, 100%/100% Coverlet)

### 2.1. Диаграмма подсистем

```mermaid
flowchart LR
    UI["Vue 3 Dashboard / WS Clients"] -->|"HTTP Bearer / WS ?token="| API["ApiRouter (CORS + Controllers)"]
    API --> Auth["AuthController -> AuthService / HmacTokenFactory"]
    API --> Games["GamesController (GET/POST /games, /games/from-text)"]
    API --> Mig["MigrationController (+ POST /migrate/thread)"]
    API --> Cluster["ClusterController (GET /cluster/state, GET /metrics)"]
    API --> WS["WebSocketController"]
    WS --> State{"IWebSocketSessionState"}
    State -->|"mode=player"| PState["PlayerSessionState (Route via Dictionary)"]
    State -->|"mode=spectator"| SState["SpectatorSessionState (read-only)"]
    PState --> Router["IGameRouter (O(1))"]
    Games --> Runtime["ServerRuntimeState"]
    Mig --> Runtime
    Cluster --> Metrics["ServerMetrics (Interlocked)"]
    Cluster --> Runtime
```

### 2.2. Авторизация и роли (`SpaceBattle.Server/Api/Auth/`)
- **`UserRole`** (`public static class`): строковые константы `"Player"`, `"Spectator"`, `"Admin"` (без `switch` по `enum`).
- **`UserAccount`** (`sealed class`, без `record`): `UserId`, `Username`, `PasswordHash` (Base64 PBKDF2-SHA256 с солью через `Rfc2898DeriveBytes.Pbkdf2`), `Role`, `CreatedAtUtc`.
- **`AuthTokenPayload`** (`sealed class`): `UserId`, `Username`, `Role`, `ExpiresAtUnixSeconds`.
- **`HmacTokenFactory`** (`sealed class`, маркер `Factory`): подписывает и верифицирует токен формата `base64url(payloadJson).base64url(hmacSha256)` с использованием `CryptographicOperations.FixedTimeEquals`.
- **`IAuthService` / `AuthStore`**:
  - `ConcurrentDictionary<string, UserAccount>` (case-insensitive по `Username`).
  - Опциональная загрузка/сохранение JSON-файла (`--users-file`).
  - При старте, если заданы `--admin-user` и `--admin-password` (или в `ServerOptions`), создаётся seed-администратор.
  - Методы: `Register(username, password, role)`, `Login(username, password)`, `TryValidateToken(token, out AuthTokenPayload payload)`, `ListUsers()`, `CreateOrPromoteAdmin(username, password)`.
- **`AuthRequestValidator`** (`sealed class`):
  - Читает токен из заголовка `Authorization: Bearer <token>` либо из query-параметра `?token=...` (для WebSocket).
  - При `ServerOptions.RequireAuth == false` пропускает анонимные запросы; при `true` проверяет валидность токена и требуемую роль (`Admin` для `/admin/*`, `/migrate/*`, `GET /auth/users`, `POST /auth/admins`).
- **`AuthController`** (`[Route("auth")]`):
  - `POST /auth/register` — `{ "username": "...", "password": "...", "role": "Player|Spectator" }` → `201 Created` `{ "user_id": "...", "username": "...", "role": "...", "token": "..." }` (`409` при дубликате).
  - `POST /auth/login` — `{ "username": "...", "password": "..." }` → `200 OK` `{ "user_id": "...", "username": "...", "role": "...", "token": "..." }` (`401` при неверном пароле).
  - `GET /auth/users` (`Admin`) → `200 OK` список пользователей без `PasswordHash`.
  - `POST /auth/admins` (`Admin`) → `{ "username": "...", "password": "..." }` → `201 Created` / `200 OK` создание нового или повышение существующего пользователя до `Admin`.

### 2.3. Spectator Mode на GoF `State` (`SpaceBattle.Server/Api/Messaging/`, `ПЗ_7`)
1. **`IWebSocketSessionState`**:
   ```csharp
   public interface IWebSocketSessionState
   {
       void HandleMessage(ReadOnlySpan<byte> payload);
   }
   ```
   В `WebSocketMessageLoop` убираются `if/else if` по `MessageRoutingStatus` и нет `if (isSpectator)`.
2. **`PlayerSessionState : IWebSocketSessionState`**:
   - Декодирует входящий JSON через `ICommandMessageDecoding`.
   - При наличии аутентифицированного `authenticatedPlayerId` принудительно проставляет `message.PlayerId` (не даёт подменить чужой `PlayerId`).
   - Проверяет `_isIngressPaused()`.
   - Вызывает `_router.Route(message)` и обрабатывает `MessageRoutingStatus` через словарь `Dictionary<MessageRoutingStatus, Action<CommandDescription>>` (`0` `if/else if` по статусу маршрутизации).
3. **`SpectatorSessionState : IWebSocketSessionState`**:
   - На любое входящее сообщение сразу отправляет `EncodeError("spectator_read_only", _gameId, "spectator_read_only")` без обращения к `IGameRouter` и без проверок ролей.
4. **`WebSocketController`** (`GET /ws?gameId=...&mode=player|spectator&token=...`):
   - Выбирает `IWebSocketSessionState` через таблицу режимов (`Dictionary<string, Func<...>>`).
   - Подписывает соединение в `IGameConnectionRegistry` (учёт `ServerMetrics.IncrementSpectators` / `DecrementSpectators` для `mode=spectator`).
   - **Initial snapshot при подключении:** после `Subscribe` ставит на поток игры неблокирующую команду `Game.State.Serialize` и отправляет текущий кадр состояния напрямую подключившемуся `sender` (зрителю не нужно ждать следующего тика).
5. **Уведомление `game_migrated` (`MigrateGameToRemoteCommand`):**
   - После успешного ответа `200 OK` от `POST /migrate/import` на целевой ноде сервер публикует в `IGameConnectionRegistry` JSON-событие:
     ```json
     { "type": "game_migrated", "game_id": "...", "target_url": "http://127.0.0.1:5002" }
     ```
     чтобы Vue-дашборд и зрители автоматически переподключились к `target_url`.

### 2.4. Control API игр, потоков и кластера
- **`GamesController`** (`[Route("games")]`):
  - `GET /games` → список активных игр: `game_id`, `thread_index`, `rules_version`, `current_step`, `connections_count`, `status`.
  - `GET /games/{gameId}` → детальная карточка игры (`404`, если не найдена).
  - `POST /games` — `{ "game_id": "optional", "rules_json": "{...}", "thread_index": 0, "command_limit": 100 }` → `201 Created` `{ "game_id": "...", "thread_index": 0 }`.
  - `POST /games/from-text` — `text/plain` с 4-строчным русским DSL → переводит через `"Game.Rules.TextToJson"` (`D-022`), создаёт игру через `"Game.Create.Transferable"` → `201 Created` `{ "game_id": "...", "rules_json": "..." }`.
- **`MigrationController`** (расширение существующего контроллера):
  - `POST /migrate/thread` — `{ "game_id": "...", "target_thread_index": 1 }` → проверяет существование игры и допустимость индекса потока, вызывает `"Game.Transfer"` → `200 OK` `{ "status": "transferred", "game_id": "...", "target_thread_index": 1 }`.
- **`ClusterController`**:
  - `GET /cluster/state` → `{ "node_name": "...", "scope_version": 1, "ingress_paused": false, "threads": [{ "index": 0, "queue_depth": 0, "active_proxies": 0, "games": ["..."] }], "recent_exceptions": [...] }`.
  - `GET /metrics` → `text/plain; version=0.0.4` со счётчиками `ServerMetrics` (lock-free `Interlocked`):
    - `spacebattle_messages_total`
    - `spacebattle_active_games`
    - `spacebattle_queue_depth`
    - `spacebattle_errors_total`
    - `spacebattle_migrations_total`
    - `spacebattle_hot_reloads_total`
    - `spacebattle_spectators_total`
- **`ApiRouter`:** добавляет CORS-политику из `ServerOptions.CorsOrigins` (по умолчанию `"*"`, `AllowAnyHeader`, `AllowAnyMethod`).

---

## 3. План файлов (`Create` / `Modify`) и тестов (100% Line & Branch)

### 3.1. `Create` (`SpaceBattle/SpaceBattle.Server/`)
| Файл | Назначение |
| :--- | :--- |
| `Api/Auth/UserRole.cs` | Константы ролей `Player`, `Spectator`, `Admin`. |
| `Api/Auth/UserAccount.cs` | Сущность пользователя (без `record`). |
| `Api/Auth/AuthTokenPayload.cs` | Payload подписанного токена. |
| `Api/Auth/HmacTokenFactory.cs` | Выпуск и верификация `HMACSHA256`-токена (`FixedTimeEquals`). |
| `Api/Auth/IAuthService.cs` | Контракт сервиса аутентификации и ролей. |
| `Api/Auth/AuthStore.cs` | `ConcurrentDictionary` + PBKDF2-SHA256 + опциональный JSON-файл. |
| `Api/Auth/AuthRequestValidator.cs` | Проверка Bearer / `?token=` с учётом `ServerOptions.RequireAuth`. |
| `Api/Controllers/AuthController.cs` | `POST /auth/register`, `POST /auth/login`, `GET /auth/users`, `POST /auth/admins`. |
| `Api/Messaging/IWebSocketSessionState.cs` | Интерфейс GoF `State` для WebSocket-сессии. |
| `Api/Messaging/PlayerSessionState.cs` | Маршрутизация команд игрока с таблицей `MessageRoutingStatus`. |
| `Api/Messaging/SpectatorSessionState.cs` | Read-only состояние зрителя (`spectator_read_only`). |
| `Api/Metrics/ServerMetrics.cs` | Lock-free `Interlocked`-счётчики и Prometheus formatter. |
| `Api/Controllers/GamesController.cs` | `GET /games`, `GET /games/{gameId}`, `POST /games`, `POST /games/from-text`. |
| `Api/Controllers/ClusterController.cs` | `GET /cluster/state`, `GET /metrics`. |

### 3.2. `Modify` (`SpaceBattle/SpaceBattle.Server/`)
| Файл | Изменения |
| :--- | :--- |
| `ServerOptions.cs` | Добавить `RequireAuth`, `AuthSecret`, `UsersFilePath`, `AdminUser`, `AdminPassword`, `NodeName`, `CorsOrigins`. |
| `ServerRuntimeContext.cs` | Добавить `IAuthService`, `AuthRequestValidator`, `ServerMetrics`, делегаты создания игр, переноса между потоками и получения снимка кластера. |
| `ServerRegisterController.cs` | Парсинг CLI-флагов `--require-auth`, `--auth-secret`, `--users-file`, `--admin-user`, `--admin-password`, `--node-name`; инкремент счётчиков `ServerMetrics` в `Exception.Handle`, `HotReload` и `Migrate`. |
| `Api/ApiRouter.cs` | Регистрация `Cors` и `Auth` / `Metrics` сервисов. |
| `Api/Messaging/WebSocketMessageLoop.cs` | Принимает `IWebSocketSessionState` вместо прямых `if/else if` по `MessageRoutingStatus`. |
| `Api/Messaging/WebSocketSessionFactory.cs` | Создание сессий с `PlayerSessionState` / `SpectatorSessionState`. |
| `Api/Controllers/WebSocketController.cs` | Query-параметры `mode` и `token`, проверка доступа, initial snapshot при подключении. |
| `Api/Controllers/AdminController.cs` | Проверка роли `Admin` через `AuthRequestValidator`. |
| `Api/Controllers/MigrationController.cs` | Проверка роли `Admin`, добавление `POST /migrate/thread`. |
| `Transfer/MigrateGameToRemoteCommand.cs` | Публикация события `game_migrated` в `IGameConnectionRegistry` после успешного импорта. |

### 3.3. План тестов (`SpaceBattle/SpaceBattle.Tests/Server/`)
- `AuthServiceAndControllerTests.cs`: регистрация (успех/дубликат/невалидная роль), логин (успех/неверный пароль), истекший и подделанный HMAC-токен, `GET /auth/users` (`401`/`403`/`200`), `POST /auth/admins` (создание и повышение роли), opt-in `RequireAuth`.
- `SpectatorSessionTests.cs`: `PlayerSessionState` (все значения `MessageRoutingStatus` через словарь, подстановка `PlayerId`), `SpectatorSessionState` (`spectator_read_only`), `WebSocketController` initial snapshot при подключении, публикация `game_migrated` при удалённой миграции.
- `GamesAndClusterControllerTests.cs`: `GET /games`, `GET /games/{gameId}` (`200`/`404`), `POST /games`, `POST /games/from-text` (валидный и невалидный DSL), `POST /migrate/thread` (`200`/`400`/`404`), `GET /cluster/state`, `GET /metrics` (Prometheus-формат и точность `Interlocked`-счётчиков).

### 3.3.1. Политика `if` (`ПЗ_7`, `D-029`)
- Выбор режима WebSocket (`player` / `spectator`) и маршрутизация статусов `MessageRoutingStatus` выполняются строго через `IWebSocketSessionState` и `Dictionary`-диспетчеризацию (`0` `if (isSpectator)` и `0` `if/else if` по статусам).
- Проверка ролей/токенов инкапсулирована в `AuthRequestValidator` (единая граница HTTP/WS).
- `code-reviewer-qa` проверяет отсутствие лишних `if` в новых контроллерах и обработчиках.

### 3.4. Команды верификации
```bash
set -o pipefail
python3 .agents/hooks/ooand-lint-gate.py --check-all .
dotnet format SpaceBattle/SpaceBattle.sln --verify-no-changes
dotnet build SpaceBattle/SpaceBattle.sln --no-incremental
dotnet test SpaceBattle/SpaceBattle.sln --no-build --collect:"XPlat Code Coverage"
```
