<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { createGame, createGameFromText, listGames } from '../api/client'
import { decodeEntities, GameSocketClient, type ConnectionState } from '../api/gameSocket'
import { buildStandardMatchRulesJson, RUSSIAN_DSL_PRESET } from '../data/presets'
import { useSession } from '../composables/useSession'
import { useTheme } from '../composables/useTheme'
import type { DecodedEntity, GameSummaryDto, PlayerCommandType, ServerFrame } from '../types/api'
import SpaceCanvas from './SpaceCanvas.vue'

const props = defineProps<{
  focusGameId?: string | null
}>()

const emit = defineEmits<{
  (e: 'open-replay', gameId: string): void
  (e: 'open-guide'): void
}>()

const session = useSession()
const { theme } = useTheme()

const games = ref<GameSummaryDto[]>([])
const selectedGameId = ref('')
const mode = ref<'spectator' | 'player'>('spectator')
const selectedShipId = ref(1)
const threadIndex = ref(0)
const commandLimit = ref(1000)
const createMode = ref<'json' | 'dsl'>('json')
const newGameId = ref('')
const rulesJson = ref(buildStandardMatchRulesJson(session.state.userId))
const rulesEditedManually = ref(false)
const dslText = ref(RUSSIAN_DSL_PRESET)
let demoSequenceTimer: ReturnType<typeof setTimeout> | null = null

const connectionState = ref<ConnectionState>('disconnected')
const activeSocketUrl = ref('')
const step = ref(0)
const gameStatus = ref('idle')
const winner = ref<string | null>(null)
const gameOver = ref(false)
const entities = ref<DecodedEntity[]>([])
const eventLog = ref<string[]>([])
const notice = ref<{ kind: 'error' | 'success'; text: string } | null>(null)
const loadingGames = ref(false)
const showInlineGuide = ref(true)

const playerShips = computed(() =>
  entities.value.filter((entity) => entity.objectType.toLowerCase().includes('ship'))
)

const connectionLabel = computed(() => {
  switch (connectionState.value) {
    case 'connected':
      return 'Подключено'
    case 'connecting':
      return 'Подключение...'
    case 'migrating':
      return 'Миграция...'
    case 'error':
      return 'Ошибка'
    default:
      return 'Отключено'
  }
})

function formatGameStatus(status: string): string {
  const s = status.toLowerCase()
  if (s === 'running') return 'Идёт'
  if (s === 'finished') return 'Завершён'
  if (s === 'idle') return 'Ожидание'
  return status
}

function pushLog(message: string): void {
  const stamp = new Date().toLocaleTimeString('ru-RU')
  eventLog.value = [`[${stamp}] ${message}`, ...eventLog.value].slice(0, 60)
}

const socketClient = new GameSocketClient({
  onStateChange(nextState, url) {
    connectionState.value = nextState
    activeSocketUrl.value = url
  },
  onFrame(frame: ServerFrame) {
    if ('type' in frame) {
      pushLog(`Миграция ${frame.game_id} → ${frame.target_url}`)
      return
    }
    if (frame.kind === 'state') {
      step.value = frame.step
      gameStatus.value = frame.status
      winner.value = frame.winner
      gameOver.value = frame.status === 'finished'
      entities.value = decodeEntities(frame.objects)
      pushLog(`состояние шаг=${frame.step} объектов=${entities.value.length}`)
      return
    }
    if (frame.kind === 'game_over') {
      step.value = frame.step
      gameStatus.value = frame.status
      winner.value = frame.winner
      gameOver.value = true
      pushLog(`матч завершён победитель=${frame.winner ?? 'ничья'}`)
      return
    }
    if (frame.kind === 'error') {
      notice.value = { kind: 'error', text: `${frame.code}: ${frame.message}` }
      pushLog(`ошибка ${frame.code}: ${frame.message}`)
    }
  },
  onMigrated(targetUrl, gameId) {
    session.setActiveNodeUrl(targetUrl)
    notice.value = {
      kind: 'success',
      text: `Матч ${gameId} перенесён на ${targetUrl}, переподключение выполнено.`
    }
  },
  onError(message) {
    pushLog(message)
  }
})

async function refreshGames(): Promise<void> {
  loadingGames.value = true
  try {
    games.value = await listGames(session.state.activeNodeUrl, session.state.token)
    if (!selectedGameId.value && games.value.length > 0) {
      selectedGameId.value = games.value[0].game_id
    }
  } catch (err) {
    notice.value = {
      kind: 'error',
      text: err instanceof Error ? err.message : 'Не удалось загрузить список матчей'
    }
  } finally {
    loadingGames.value = false
  }
}

function connectToSelectedGame(): void {
  if (!selectedGameId.value) {
    return
  }
  notice.value = null
  gameOver.value = false
  winner.value = null
  socketClient.connect({
    baseUrl: session.state.activeNodeUrl,
    gameId: selectedGameId.value,
    mode: mode.value,
    token: session.state.token
  })
}

function disconnectSocket(): void {
  socketClient.disconnect()
}

function sendPlayerCommand(commandType: PlayerCommandType): void {
  if (!selectedGameId.value) {
    return
  }
  const sent = socketClient.sendCommand({
    id: `${Date.now()}-${Math.random().toString(16).slice(2, 8)}`,
    type: commandType,
    game_item_id: Number(selectedShipId.value),
    game_id: selectedGameId.value,
    player_id: session.state.userId ?? session.state.username ?? 'player-1',
    step: step.value
  })
  if (!sent) {
    notice.value = { kind: 'error', text: 'WebSocket не подключён.' }
    return
  }
  pushLog(`отправлено ${commandType} для корабля #${selectedShipId.value}`)
}

function clearDemoSequence(): void {
  if (demoSequenceTimer !== null) {
    clearTimeout(demoSequenceTimer)
    demoSequenceTimer = null
  }
}

function runDemoSequence(): void {
  clearDemoSequence()
  const sequence: PlayerCommandType[] = [
    'Macro.Move',
    'Macro.Move',
    'Macro.Shoot',
    'Macro.Rotate',
    'Macro.Move'
  ]
  let index = 0
  const tick = () => {
    if (index >= sequence.length || connectionState.value !== 'connected') {
      demoSequenceTimer = null
      return
    }
    sendPlayerCommand(sequence[index])
    index += 1
    if (index < sequence.length) {
      demoSequenceTimer = setTimeout(tick, 300)
    } else {
      demoSequenceTimer = null
    }
  }
  tick()
}

function onKeyDown(event: KeyboardEvent): void {
  if (connectionState.value !== 'connected' || mode.value !== 'player') {
    return
  }
  const target = event.target as HTMLElement | null
  if (target) {
    const tag = target.tagName.toLowerCase()
    if (tag === 'input' || tag === 'textarea' || tag === 'select') {
      return
    }
  }
  const key = event.key.toLowerCase()
  if (key === 'w' || key === 'ц') {
    event.preventDefault()
    sendPlayerCommand('Macro.Move')
  } else if (key === 'r' || key === 'к') {
    event.preventDefault()
    sendPlayerCommand('Macro.Rotate')
  } else if (event.code === 'Space' || event.key === ' ') {
    event.preventDefault()
    sendPlayerCommand('Macro.Shoot')
  }
}

async function handleCreateGame(): Promise<void> {
  notice.value = null
  try {
    let created: GameSummaryDto
    if (createMode.value === 'json') {
      created = await createGame(
        session.state.activeNodeUrl,
        {
          game_id: newGameId.value.trim() ? newGameId.value.trim() : null,
          rules_json: rulesJson.value,
          thread_index: Number(threadIndex.value),
          command_limit: Number(commandLimit.value)
        },
        session.state.token
      )
    } else {
      created = await createGameFromText(
        session.state.activeNodeUrl,
        dslText.value,
        newGameId.value.trim() || undefined,
        session.state.token
      )
    }
    notice.value = { kind: 'success', text: `Создан матч ${created.game_id}` }
    if (session.state.role !== 'Spectator') {
      mode.value = 'player'
      selectedShipId.value = 1
    }
    await refreshGames()
    selectedGameId.value = created.game_id
    connectToSelectedGame()
  } catch (err) {
    notice.value = {
      kind: 'error',
      text: err instanceof Error ? err.message : 'Не удалось создать матч'
    }
  }
}

watch(
  () => session.state.userId,
  (userId) => {
    if (!rulesEditedManually.value) {
      rulesJson.value = buildStandardMatchRulesJson(userId)
    }
  }
)

watch(
  () => session.state.activeNodeUrl,
  () => {
    refreshGames()
  }
)

watch(
  () => props.focusGameId,
  async (nextId) => {
    if (nextId && nextId.trim()) {
      await refreshGames()
      selectedGameId.value = nextId.trim()
      connectToSelectedGame()
    }
  }
)

onMounted(() => {
  refreshGames()
  window.addEventListener('keydown', onKeyDown)
})

onBeforeUnmount(() => {
  clearDemoSequence()
  window.removeEventListener('keydown', onKeyDown)
  socketClient.disconnect()
})
</script>

<template>
  <div class="stack">
    <div v-if="notice" class="notice" :class="notice.kind">{{ notice.text }}</div>

    <div v-if="games.length === 0 && showInlineGuide" class="quick-start-inline row-between">
      <div class="stack-sm">
        <strong style="font-size: 13px">Активных матчей пока нет</strong>
        <span class="subtle" style="font-size: 12px">
          Создайте матч справа из JSON-сценария или русского DSL, либо откройте демо-матч во вкладке «Реплеи».
        </span>
      </div>
      <div class="row">
        <button type="button" class="sm" @click="emit('open-guide')">Как начать играть</button>
        <button type="button" class="sm ghost" @click="showInlineGuide = false">Скрыть</button>
      </div>
    </div>

    <div class="grid-arena">
      <div class="stack">
        <section class="panel stack">
          <div class="section-block stack">
            <div class="row-between">
              <h2>Матчи</h2>
              <button type="button" class="sm" :disabled="loadingGames" @click="refreshGames">
                Обновить
              </button>
            </div>

            <div v-if="games.length === 0" class="muted" style="font-size: 13px">
              Активные матчи не найдены.
            </div>
            <div v-else class="stack-sm">
              <div v-for="game in games" :key="game.game_id" class="list-row">
                <button
                  type="button"
                  class="list-item"
                  :class="{ active: selectedGameId === game.game_id }"
                  @click="selectedGameId = game.game_id"
                >
                  <span class="mono list-item-id">{{ game.game_id }}</span>
                  <span class="badge">{{ formatGameStatus(game.status) }} · T{{ game.thread_index }}</span>
                </button>
                <button
                  type="button"
                  class="sm"
                  title="Открыть реплей матча"
                  @click="emit('open-replay', game.game_id)"
                >
                  Реплей
                </button>
              </div>
            </div>

            <div class="field">
              <label for="arena-mode">Режим подключения</label>
              <select id="arena-mode" v-model="mode">
                <option value="spectator">Зритель</option>
                <option value="player">Игрок</option>
              </select>
            </div>

            <div class="row">
              <button
                type="button"
                class="primary"
                :disabled="!selectedGameId"
                @click="connectToSelectedGame"
              >
                Подключиться
              </button>
              <button type="button" @click="disconnectSocket">Отключиться</button>
              <button
                v-if="selectedGameId"
                type="button"
                @click="emit('open-replay', selectedGameId)"
              >
                Реплей
              </button>
              <span
                class="badge"
                :class="
                  connectionState === 'connected'
                    ? 'ok'
                    : connectionState === 'error'
                      ? 'err'
                      : connectionState === 'migrating'
                        ? 'warn'
                        : ''
                "
              >
                {{ connectionLabel }}
              </span>
            </div>
            <div
              v-if="activeSocketUrl"
              class="muted mono"
              style="font-size: 11px; word-break: break-all"
            >
              {{ activeSocketUrl }}
            </div>
          </div>

          <div v-if="mode === 'player'" class="section-block stack">
            <h2>Команды игрока</h2>
            <div class="field">
              <label for="ship-id">Корабль</label>
              <select v-if="playerShips.length > 0" id="ship-id" v-model.number="selectedShipId">
                <option v-for="ship in playerShips" :key="ship.id" :value="Number(ship.id)">
                  #{{ ship.id }} ({{ ship.ownerId || 'без владельца' }})
                </option>
              </select>
              <input v-else id="ship-id" v-model.number="selectedShipId" type="number" min="1" />
            </div>
            <div class="row">
              <button type="button" class="primary" @click="sendPlayerCommand('Macro.Move')">
                Движение
              </button>
              <button type="button" @click="sendPlayerCommand('Macro.Rotate')">
                Поворот
              </button>
              <button type="button" class="danger" @click="sendPlayerCommand('Macro.Shoot')">
                Выстрел
              </button>
              <button
                type="button"
                :disabled="connectionState !== 'connected'"
                @click="runDemoSequence"
              >
                Серия ходов (демо)
              </button>
            </div>
          </div>

          <div class="section-block stack">
            <h2>Создать матч</h2>
            <div class="segmented" role="group" aria-label="Формат правил">
              <button
                type="button"
                :class="{ active: createMode === 'json' }"
                @click="createMode = 'json'"
              >
                JSON-правила
              </button>
              <button
                type="button"
                :class="{ active: createMode === 'dsl' }"
                @click="createMode = 'dsl'"
              >
                Русский DSL
              </button>
            </div>

            <div class="field">
              <label for="new-game-id">ID матча (необязательно)</label>
              <input id="new-game-id" v-model="newGameId" placeholder="автогенерация" />
            </div>

            <template v-if="createMode === 'json'">
              <div class="row">
                <div class="field" style="flex: 1">
                  <label for="thread-index">Поток</label>
                  <input id="thread-index" v-model.number="threadIndex" type="number" min="0" />
                </div>
                <div class="field" style="flex: 1">
                  <label for="command-limit">Лимит команд</label>
                  <input id="command-limit" v-model.number="commandLimit" type="number" min="1" />
                </div>
              </div>
              <div class="field">
                <label for="rules-json">Правила (JSON)</label>
                <textarea
                  id="rules-json"
                  v-model="rulesJson"
                  rows="7"
                  @input="rulesEditedManually = true"
                />
              </div>
            </template>

            <template v-else>
              <div class="field">
                <label for="dsl-text">Описание сценария (text/plain)</label>
                <textarea id="dsl-text" v-model="dslText" rows="6" />
              </div>
            </template>

            <button type="button" class="primary" @click="handleCreateGame">
              Создать и подключиться
            </button>
          </div>
        </section>
      </div>

      <div class="stack">
        <section class="panel">
          <SpaceCanvas
            :entities="entities"
            :step="step"
            :status="gameStatus"
            :winner="winner"
            :game-over="gameOver"
            :selected-entity-id="selectedShipId"
            :theme="theme"
          />
        </section>

        <section class="panel stack">
          <div class="row-between">
            <h2>Объекты ({{ entities.length }})</h2>
          </div>
          <div class="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>ID</th>
                  <th>Тип</th>
                  <th>Владелец</th>
                  <th>Позиция</th>
                  <th>Угол</th>
                  <th>Топливо</th>
                  <th>Боезапас</th>
                  <th>Жив</th>
                </tr>
              </thead>
              <tbody>
                <tr v-if="entities.length === 0">
                  <td colspan="8" class="muted">Состояние объектов ещё не получено.</td>
                </tr>
                <tr v-for="entity in entities" :key="entity.id">
                  <td class="mono">{{ entity.id }}</td>
                  <td>{{ entity.objectType }}</td>
                  <td>{{ entity.ownerId || '—' }}</td>
                  <td class="mono">[{{ entity.x }}, {{ entity.y }}]</td>
                  <td class="mono">{{ entity.angleNumerator }}/{{ entity.angleDenominator }}</td>
                  <td class="mono">{{ entity.fuel ?? '—' }}</td>
                  <td class="mono">{{ entity.ammo ?? '—' }}</td>
                  <td>
                    <span class="badge" :class="entity.isAlive ? 'ok' : 'err'">
                      {{ entity.isAlive ? 'Да' : 'Нет' }}
                    </span>
                  </td>
                </tr>
              </tbody>
            </table>
          </div>
        </section>

        <section class="panel stack">
          <h2>Журнал WebSocket</h2>
          <div class="event-log">
            <div v-if="eventLog.length === 0" class="muted">Ожидание кадров...</div>
            <div v-for="(entry, index) in eventLog" :key="index">{{ entry }}</div>
          </div>
        </section>
      </div>
    </div>
  </div>
</template>
