# Спецификация `07`: Vue 3 дашборд (`dashboard/`) и скрипт запуска кластера

> **Статус:** Design Spec (UI не реализуется до завершения Specs `05` и `06`)  
> **Связанные решения:** [`D-027`, `D-028`](../DECISIONS.md)  
> **Зависимости (DAG):** `06-auth-spectator-and-control-api.md`

---

## 1. Назначение и изоляция
Единая интерактивная панель управления и демонстрации сервера SpaceBattle на защите:
- просмотр живых матчей в реальном времени (режим зрителя и игрока);
- визуальное переключение игр между рабочими потоками и между двумя нодами (`node-1`, `node-2`);
- аналитика и метрики нагрузки (`msg/sec`, глубина очередей, ошибки, миграции, hot-reloads);
- администрирование (регистрация, логин, подключение новых админов, hot-reload `.dll` плагинов).

**Изоляция от C#-решения:** весь фронтенд размещается в отдельном каталоге `dashboard/` вне `SpaceBattle/SpaceBattle.sln` — нулевое влияние на `100%/100%` Coverlet, `dotnet format` и `ooand-lint-gate.py`.

---

## 2. Стек
- **Vue 3** (Composition API, `<script setup lang="ts">`) — **не React**.
- **TypeScript** + **Vite**.
- **HTML5 2D Canvas** для отрисовки космической арены, секторов `20×20`, кораблей и торпед.
- Лёгкие reactive composables (без лишних зависимостей; Pinia — опционально).
- Прямая работа с REST + WebSocket API Spec `06` (включённый CORS на `SpaceBattle.Server`).

---

## 3. Структура 4 вкладок и маппинг на API (Spec `06`)

| Вкладка | Что отображает / действия | Используемые эндпоинты (Spec `06`) |
| :--- | :--- | :--- |
| **1. Арена и Зритель** | Список активных игр, переключатель **Зритель (Live)** / **Игрок**, 2D Canvas (позиции, углы, топливо, боезапас, сектора `20×20`, баннер `game_over`), создание игры из JSON или 4-строчного русского DSL, автопереподключение при событии `game_migrated`. | `GET /games`, `GET /games/{id}`, `POST /games`, `POST /games/from-text`, `WS /ws?gameId=...&mode=spectator\|player&token=...` |
| **2. Кластер и Миграция** | Карточки нод (`node-1:5001`, `node-2:5002`), дорожки рабочих потоков `ServerThread 0..N` с играми, индикаторы `active_proxies` / карантина, кнопки **перенести на поток**, **мигрировать на ноду**, **Snapshot & Shutdown**. | `GET /cluster/state`, `POST /migrate/thread`, `POST /migrate/start`, `POST /admin/shutdown?snapshotPath=...` |
| **3. Аналитика и Метрики** | Живые графики (парсинг Prometheus text format раз в 1 с): `msg/sec`, глубина очередей потоков, активные игры, зрители, ошибки, миграции, hot-reloads. | `GET /metrics`, `GET /cluster/state` |
| **4. Админка, Плагины и Доступ** | Регистрация и логин (`Player` / `Spectator` / `Admin`), таблица пользователей, форма **добавить / повысить админа**, запуск hot-reload `.dll` плагинов и отображение текущей версии `GameBaseScope_vN`. | `POST /auth/register`, `POST /auth/login`, `GET /auth/users`, `POST /auth/admins`, `POST /admin/hot-reload?pluginsDir=...` |

---

## 4. Скрипт запуска кластера (`scripts/start-cluster.sh`)
Планируемый скрипт одной командой:
1. Собирает `SpaceBattle.Server` (`dotnet build`).
2. Поднимает `node-1` на `:5001` (`--node-name node-1 --require-auth`) и `node-2` на `:5002` (`--node-name node-2 --require-auth`) с общим `--auth-secret` и seed-администратором.
3. Ожидает готовности `/health` на обеих нодах.
4. При наличии `dashboard/package.json` опционально запускает `npm run dev` (Vite dev server).
5. Перехватывает `SIGINT`/`SIGTERM` и корректно завершает процессы.

---

## 5. План структуры каталога `dashboard/` (после Specs `05` и `06`)
- `dashboard/index.html`, `package.json`, `vite.config.ts`, `tsconfig.json`
- `dashboard/src/main.ts`, `App.vue`
- `dashboard/src/api/client.ts` (REST + auth header + Prometheus parser)
- `dashboard/src/api/gameSocket.ts` (WebSocket + auto-reconnect on `game_migrated`)
- `dashboard/src/components/ArenaTab.vue` + `SpaceCanvas.vue`
- `dashboard/src/components/ClusterTab.vue`
- `dashboard/src/components/MetricsTab.vue`
- `dashboard/src/components/AdminTab.vue`
