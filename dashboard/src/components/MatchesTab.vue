<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { listGames } from '../api/client'
import { decodeEntities, GameSocketClient, type ConnectionState } from '../api/gameSocket'
import { useLiveMatches } from '../composables/useLiveMatches'
import { useSession } from '../composables/useSession'
import { useTheme } from '../composables/useTheme'
import type { DecodedEntity, GameSummaryDto, ServerFrame } from '../types/api'
import SpaceCanvas from './SpaceCanvas.vue'

const props = defineProps<{
  focusGameId?: string | null
}>()

const emit = defineEmits<{
  (e: 'open-replay', gameId: string): void
}>()

const session = useSession()
const { theme } = useTheme()
const liveMatches = useLiveMatches()

const games = ref<GameSummaryDto[]>([])
const selectedGameId = ref('')
const loadingGames = ref(false)
const startingMatch = ref(false)
const connectionState = ref<ConnectionState>('disconnected')
const step = ref(0)
const gameStatus = ref('idle')
const winner = ref<string | null>(null)
const gameOver = ref(false)
const entities = ref<DecodedEntity[]>([])
const eventLog = ref<string[]>([])
const notice = ref<{ kind: 'error' | 'success'; text: string } | null>(null)

const activeLiveMatch = computed(() =>
  selectedGameId.value ? liveMatches.getMatch(selectedGameId.value) : undefined
)

const ships = computed(() =>
  entities.value.filter((entity) => entity.objectType.toLowerCase().includes('ship'))
)

const connectionBadge = computed(() => {
  switch (connectionState.value) {
    case 'connected':
      return { text: 'В эфире', variant: 'ok' }
    case 'connecting':
      return { text: 'Подключение...', variant: '' }
    case 'migrating':
      return { text: 'Миграция...', variant: 'warn' }
    case 'error':
      return { text: 'Ошибка связи', variant: 'err' }
    default:
      return null
  }
})

function formatShortId(gameId: string): string {
  if (gameId.length <= 14) {
    return gameId
  }
  return `${gameId.slice(0, 8)}…${gameId.slice(-4)}`
}

function formatGameStatus(status: string): string {
  const s = status.toLowerCase()
  if (s === 'running') return 'Идёт'
  if (s === 'finished') return 'Завершён'
  if (s === 'idle') return 'Ожидание'
  return status
}

function angleDeg(entity: DecodedEntity): number {
  return Math.round((((entity.angleNumerator / entity.angleDenominator) * 360) % 360 + 360) % 360)
}

function pushLog(message: string): void {
  const stamp = new Date().toLocaleTimeString('ru-RU')
  eventLog.value = [`[${stamp}] ${message}`, ...eventLog.value].slice(0, 60)
}

const socketClient = new GameSocketClient({
  onStateChange(nextState) {
    connectionState.value = nextState
  },
  onFrame(frame: ServerFrame) {
    if ('type' in frame) {
      pushLog(`Миграция матча ${formatShortId(frame.game_id)}`)
      return
    }
    if (frame.kind === 'state') {
      step.value = frame.step
      gameStatus.value = frame.status
      winner.value = frame.winner
      gameOver.value = frame.status === 'finished'
      entities.value = decodeEntities(frame.objects)
      pushLog(`Шаг ${frame.step}: объектов ${entities.value.length}`)
      return
    }
    if (frame.kind === 'game_over') {
      step.value = frame.step
      gameStatus.value = frame.status
      winner.value = frame.winner
      gameOver.value = true
      pushLog(`Матч завершён: ${frame.winner ?? 'ничья'}`)
      return
    }
    if (frame.kind === 'error') {
      notice.value = { kind: 'error', text: `${frame.code}: ${frame.message}` }
      pushLog(`Ошибка ${frame.code}: ${frame.message}`)
    }
  },
  onMigrated(targetUrl, gameId) {
    session.setActiveNodeUrl(targetUrl)
    selectedGameId.value = gameId
  },
  onError(message) {
    pushLog(message)
  }
})

function openMatch(gameId: string): void {
  if (!gameId) {
    return
  }
  notice.value = null
  selectedGameId.value = gameId
  step.value = 0
  gameStatus.value = 'idle'
  winner.value = null
  gameOver.value = false
  entities.value = []
  eventLog.value = []
  socketClient.connect({
    baseUrl: session.state.activeNodeUrl,
    gameId,
    mode: 'spectator',
    token: session.state.token
  })
}

async function refreshGames(): Promise<void> {
  loadingGames.value = true
  try {
    games.value = await listGames(session.state.activeNodeUrl, session.state.token)
  } catch (err) {
    notice.value = {
      kind: 'error',
      text: err instanceof Error ? err.message : 'Не удалось загрузить список матчей'
    }
  } finally {
    loadingGames.value = false
  }
}

async function startNewBotMatch(): Promise<void> {
  notice.value = null
  startingMatch.value = true
  try {
    const threadIndex = liveMatches.matches.size % 2
    const gameId = await liveMatches.startBotMatch(
      session.state.activeNodeUrl,
      session.state.token,
      threadIndex,
      { onLog: pushLog }
    )
    await refreshGames()
    openMatch(gameId)
  } catch (err) {
    notice.value = {
      kind: 'error',
      text: err instanceof Error ? err.message : 'Не удалось запустить бой ботов'
    }
  } finally {
    startingMatch.value = false
  }
}

async function startTwoLiveMatches(): Promise<void> {
  notice.value = null
  startingMatch.value = true
  try {
    const baseUrl = session.state.activeNodeUrl
    const firstId = await liveMatches.startBotMatch(baseUrl, session.state.token, 0, {
      onLog: pushLog
    })
    await liveMatches.startBotMatch(baseUrl, session.state.token, 1, {
      onLog: pushLog
    })
    await refreshGames()
    openMatch(firstId)
  } catch (err) {
    notice.value = {
      kind: 'error',
      text: err instanceof Error ? err.message : 'Не удалось запустить живые матчи'
    }
  } finally {
    startingMatch.value = false
  }
}

function handleTogglePause(): void {
  if (!selectedGameId.value) return
  liveMatches.togglePause(selectedGameId.value)
}

function handleSpeedChange(ms: number): void {
  if (!selectedGameId.value) return
  liveMatches.setSpeed(selectedGameId.value, ms)
}

function handleStopMatch(): void {
  if (!selectedGameId.value) return
  liveMatches.stopMatch(selectedGameId.value)
  pushLog('Боты остановлены')
}

watch(
  () => session.state.activeNodeUrl,
  () => {
    void refreshGames()
  }
)

watch(
  () => props.focusGameId,
  async (nextId) => {
    if (nextId && nextId.trim()) {
      await refreshGames()
      openMatch(nextId.trim())
    }
  }
)

onMounted(async () => {
  await refreshGames()
  if (props.focusGameId && props.focusGameId.trim()) {
    openMatch(props.focusGameId.trim())
  } else if (games.value.length > 0 && !selectedGameId.value) {
    openMatch(games.value[0].game_id)
  }
})

onBeforeUnmount(() => {
  socketClient.disconnect()
})
</script>

<template>
  <div class="stack">
    <div v-if="notice" class="notice" :class="notice.kind">{{ notice.text }}</div>

    <div class="matches-layout">
      <aside class="panel stack">
        <div class="row-between">
          <h2>Матчи</h2>
          <div class="row" style="gap: 8px">
            <button
              type="button"
              class="sm"
              :class="{ primary: games.length > 0 }"
              :disabled="startingMatch"
              @click="startNewBotMatch"
            >
              + Новый бой
            </button>
            <button type="button" class="sm" :disabled="loadingGames" @click="refreshGames">
              Обновить
            </button>
          </div>
        </div>

        <div v-if="games.length === 0" class="matches-empty">
          <div class="subtle" style="font-size: 13px">Запустите автономные бои ботов 2v2 для просмотра в реальном времени.</div>
          <button
            type="button"
            class="primary"
            :disabled="startingMatch"
            @click="startTwoLiveMatches"
          >
            Запустить 2 живых матча
          </button>
        </div>

        <div v-else class="stack-sm">
          <button
            v-for="game in games"
            :key="game.game_id"
            type="button"
            class="list-item"
            :class="{ active: selectedGameId === game.game_id }"
            :title="game.game_id"
            @click="openMatch(game.game_id)"
          >
            <span class="match-list-meta">
              <span v-if="liveMatches.isBotRunning(game.game_id)" class="live-dot" title="Боты активны" />
              <span class="mono list-item-id">{{ formatShortId(game.game_id) }}</span>
            </span>
            <span class="row" style="gap: 8px; flex-wrap: nowrap">
              <span class="mono muted" style="font-size: 12px">T{{ game.thread_index }}</span>
              <span
                v-if="game.status.toLowerCase() !== 'running'"
                class="badge"
                :class="game.status.toLowerCase() === 'finished' ? '' : 'warn'"
              >
                {{ formatGameStatus(game.status) }}
              </span>
            </span>
          </button>
        </div>
      </aside>

      <div class="stack">
        <div class="panel stack" style="padding: 12px 16px">
          <div class="matches-toolbar">
            <div class="row" style="gap: 8px">
              <span class="mono" style="font-weight: 600" :title="selectedGameId || undefined">
                {{ selectedGameId ? formatShortId(selectedGameId) : 'Матч не выбран' }}
              </span>
              <span v-if="selectedGameId" class="muted" style="font-size: 12px">{{ formatGameStatus(gameStatus) }}</span>
              <span v-if="selectedGameId && connectionBadge" class="badge" :class="connectionBadge.variant">
                {{ connectionBadge.text }}
              </span>
            </div>

            <div class="row" style="gap: 8px">
              <template v-if="activeLiveMatch && activeLiveMatch.status !== 'finished'">
                <select
                  :value="activeLiveMatch.intervalMs"
                  aria-label="Скорость ботов"
                  style="width: auto; padding: 4px 8px; font-size: 12px"
                  @change="handleSpeedChange(Number(($event.target as HTMLSelectElement).value))"
                >
                  <option :value="900">Медленно</option>
                  <option :value="500">Нормально</option>
                  <option :value="250">Быстро</option>
                </select>
                <button type="button" class="sm" @click="handleTogglePause">
                  {{ activeLiveMatch.paused ? 'Продолжить' : 'Пауза' }}
                </button>
                <button type="button" class="sm danger" @click="handleStopMatch">Стоп</button>
              </template>

              <button
                v-if="selectedGameId"
                type="button"
                class="sm"
                @click="emit('open-replay', selectedGameId)"
              >
                Реплей
              </button>
            </div>
          </div>
        </div>

        <SpaceCanvas
          :entities="entities"
          :step="step"
          :status="gameStatus"
          :winner="winner"
          :winner-label="winner ? session.resolveOwnerName(winner) : null"
          :game-over="gameOver"
          :hide-status="true"
          :empty-hint="selectedGameId ? '' : 'Выберите матч слева или запустите новый бой.'"
          :theme="theme"
        />

        <section v-if="selectedGameId" class="panel stack">
          <h2>Корабли ({{ ships.length }})</h2>
          <div class="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Корабль</th>
                  <th>Владелец</th>
                  <th>Позиция</th>
                  <th>Угол</th>
                  <th>Топливо</th>
                  <th>Боезапас</th>
                </tr>
              </thead>
              <tbody>
                <tr v-if="ships.length === 0">
                  <td colspan="6" class="muted">Состояние кораблей ещё не получено.</td>
                </tr>
                <tr v-for="ship in ships" :key="ship.id">
                  <td class="mono">
                    #{{ ship.id }}
                    <span v-if="!ship.isAlive" class="badge err" style="margin-left: 8px">Уничтожен</span>
                  </td>
                  <td>{{ session.resolveOwnerName(ship.ownerId) }}</td>
                  <td class="mono">({{ ship.x }}, {{ ship.y }})</td>
                  <td class="mono">{{ angleDeg(ship) }}°</td>
                  <td class="mono">{{ ship.fuel ?? '—' }}</td>
                  <td class="mono">{{ ship.ammo ?? '—' }}</td>
                </tr>
              </tbody>
            </table>
          </div>
        </section>

        <details class="details-panel">
          <summary>Журнал событий</summary>
          <div class="details-body">
            <div class="event-log">
              <div v-if="eventLog.length === 0" class="muted">Ожидание событий...</div>
              <div v-for="(entry, index) in eventLog" :key="index">{{ entry }}</div>
            </div>
          </div>
        </details>
      </div>
    </div>
  </div>
</template>
