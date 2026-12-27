# Product

<!-- impeccable:product-schema 1 -->

## Platform

web

## Users
Computer science students (team authors) and course instructors during OOAaD (Object-Oriented Analysis and Design) project defense and live engineering demos on a laptop or classroom projector, plus developers locally debugging the distributed SpaceBattle server cluster.

## Product Purpose
Provide a unified, browser-based operations and demonstration dashboard for the distributed SpaceBattle game server (`SpaceBattle.Server`): playing turn-based matches against a bot, running and spectating autonomous 2v2 bot matches, scrubbing and branching deterministic match replays, managing a 2-node cluster with live thread/node game migration, monitoring Prometheus server telemetry, and administering auth roles and hot-reloaded `.dll` plugins.

## Positioning
Directly exercises a real multi-threaded, 2-node distributed game engine (IoC scopes, GoF State, 2PC cross-node game migration, deterministic replay branching, lock-free plugin hot-reload) in real time without mock data, while staying isolated from the C# solution (`SpaceBattle/SpaceBattle.sln`) so backend 100%/100% Coverlet coverage remains untouched.

## Operating Context
- Live defense demos on a 14-inch laptop and classroom projector (light and dark lighting environments) plus local developer debugging against `node-1` (`http://127.0.0.1:5001`) and `node-2` (`http://127.0.0.1:5002`).
- Existing stack: Vue 3 (`<script setup lang="ts">`), TypeScript, Vite, Vitest, HTML5 2D Canvas, zero UI framework bloat.
- Russian-language interface.

## Capabilities and Constraints
- Must preserve all 6 tabs: `Игра` (Play), `Матчи` (Matches), `Реплеи` (Replays), `Кластер` (Cluster), `Метрики` (Metrics), `Доступ` (Admin/Auth).
- Must preserve preset scenarios (`Стандартный бой`, `Без оружия`, `Мало топлива`), custom JSON rules, Russian DSL scenario support, live 2v2 bot simulation, replay timeline scrubbing and "What if..." branching, external `/replay/viewer` link, thread/node migration, node snapshot & shutdown, Prometheus `/metrics` polling, auth (register/login/admin promotion), and plugin hot-reload (`GameBaseScope_vN`).
- Frontend lives strictly in `dashboard/` outside `SpaceBattle.sln`.
- Must support both light and dark themes.
- Surface mode: Operate (working control & demo tool).

## Evidence on Hand
- Backend REST + WebSocket API in `SpaceBattle/SpaceBattle.Server/Api/Controllers/` (`GamesController`, `ClusterController`, `MigrationController`, `AdminController`, `AuthController`, `ReplayController`, `WebSocketController`).
- Design specification in `docs/designs/07-vue-dashboard-and-cluster.md`.
- Existing Vue 3 implementation and 26 unit tests in `dashboard/`.

## Product Principles
- Clarity under live demo pressure: every tab has one obvious primary task and legible state at a glance on a projector.
- Operational honesty: show real server state, real errors, and readable player/bot identities without decorative chrome or fabricated numbers.
- Zero interference between views: hidden tabs do not steal keyboard shortcuts or spam background network requests.
- Minimal dependencies and fast local startup.

## Accessibility & Inclusion
- Full keyboard navigation on tabs (`role="tablist"`, arrow/Home/End keys) and visible focus rings.
- Respect `prefers-reduced-motion` on Canvas animations.
- Accessible labels on all inputs and icon/symbol buttons.
