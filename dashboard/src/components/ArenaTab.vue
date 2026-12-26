<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { createGame, createGameFromText, listGames } from '../api/client'
import { decodeEntities, GameSocketClient, type ConnectionState } from '../api/gameSocket'
import { RUSSIAN_DSL_PRESET, STANDARD_MATCH_RULES_JSON } from '../data/presets'
import { useSession } from '../composables/useSession'
import type { DecodedEntity, GameSummaryDto, PlayerCommandType, ServerFrame } from '../types/api'
import SpaceCanvas from './SpaceCanvas.vue'

const session = useSession()

const games = ref<GameSummaryDto[]>([])
const selectedGameId = ref('')
const mode = ref<'spectator' | 'player'>('spectator')
const selectedShipId = ref(1)
const threadIndex = ref(0)
const commandLimit = ref(1000)
const createMode = ref<'json' | 'dsl'>('json')
const newGameId = ref('')
const rulesJson = ref(STANDARD_MATCH_RULES_JSON)
const dslText = ref(RUSSIAN_DSL_PRESET)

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

const playerShips = computed(() =>
  entities.value.filter((entity) => entity.objectType.toLowerCase().includes('ship'))
)

function pushLog(message: string): void {
  const stamp = new Date().toLocaleTimeString()
  eventLog.value = [`[${stamp}] ${message}`, ...eventLog.value].slice(0, 60)
}

const socketClient = new GameSocketClient({
  onStateChange(nextState, url) {
    connectionState.value = nextState
    activeSocketUrl.value = url
  },
  onFrame(frame: ServerFrame) {
    if ('type' in frame) {
      pushLog(`Migrated ${frame.game_id} -> ${frame.target_url}`)
      return
    }
    if (frame.kind === 'state') {
      step.value = frame.step
      gameStatus.value = frame.status
      winner.value = frame.winner
      gameOver.value = frame.status === 'finished'
      entities.value = decodeEntities(frame.objects)
      pushLog(`state step=${frame.step} objects=${entities.value.length}`)
      return
    }
    if (frame.kind === 'game_over') {
      step.value = frame.step
      gameStatus.value = frame.status
      winner.value = frame.winner
      gameOver.value = true
      pushLog(`game_over winner=${frame.winner ?? 'none'}`)
      return
    }
    if (frame.kind === 'error') {
      notice.value = { kind: 'error', text: `${frame.code}: ${frame.message}` }
      pushLog(`error ${frame.code}: ${frame.message}`)
    }
  },
  onMigrated(targetUrl, gameId) {
    session.setActiveNodeUrl(targetUrl)
    notice.value = { kind: 'success', text: `Game ${gameId} migrated to ${targetUrl}; reconnected.` }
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
      text: err instanceof Error ? err.message : 'Failed to load games'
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
    player_id: session.state.username ?? 'player-1',
    step: step.value
  })
  if (!sent) {
    notice.value = { kind: 'error', text: 'WebSocket is not connected.' }
    return
  }
  pushLog(`sent ${commandType} for ship #${selectedShipId.value}`)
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
    notice.value = { kind: 'success', text: `Created game ${created.game_id}` }
    await refreshGames()
    selectedGameId.value = created.game_id
    connectToSelectedGame()
  } catch (err) {
    notice.value = {
      kind: 'error',
      text: err instanceof Error ? err.message : 'Failed to create game'
    }
  }
}

watch(
  () => session.state.activeNodeUrl,
  () => {
    refreshGames()
  }
)

onMounted(() => {
  refreshGames()
})

onBeforeUnmount(() => {
  socketClient.disconnect()
})
</script>

<template>
  <div class="stack">
    <div v-if="notice" class="notice" :class="notice.kind">{{ notice.text }}</div>

    <div class="grid-arena">
      <div class="stack">
        <section class="panel stack">
          <div class="row" style="justify-content: space-between">
            <h2 style="margin: 0">Games</h2>
            <button type="button" :disabled="loadingGames" @click="refreshGames">Refresh</button>
          </div>

          <div v-if="games.length === 0" class="muted">No active games found.</div>
          <div v-else class="stack">
            <button
              v-for="game in games"
              :key="game.game_id"
              type="button"
              class="list-item"
              :class="{ active: selectedGameId === game.game_id }"
              @click="selectedGameId = game.game_id"
            >
              <span class="mono">{{ game.game_id }}</span>
              <span class="badge">{{ game.status }} · T{{ game.thread_index }}</span>
            </button>
          </div>

          <div class="field">
            <label for="arena-mode">Connection Mode</label>
            <select id="arena-mode" v-model="mode">
              <option value="spectator">Spectator</option>
              <option value="player">Player</option>
            </select>
          </div>

          <div class="row">
            <button type="button" class="primary" :disabled="!selectedGameId" @click="connectToSelectedGame">
              Connect WS
            </button>
            <button type="button" @click="disconnectSocket">Disconnect</button>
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
              {{ connectionState }}
            </span>
          </div>
          <div v-if="activeSocketUrl" class="muted mono" style="font-size: 0.72rem; word-break: break-all">
            {{ activeSocketUrl }}
          </div>
        </section>

        <section v-if="mode === 'player'" class="panel stack">
          <h2>Player Commands</h2>
          <div class="field">
            <label for="ship-id">Ship ID</label>
            <select v-if="playerShips.length > 0" id="ship-id" v-model.number="selectedShipId">
              <option v-for="ship in playerShips" :key="ship.id" :value="Number(ship.id)">
                #{{ ship.id }} ({{ ship.ownerId || 'unowned' }})
              </option>
            </select>
            <input v-else id="ship-id" v-model.number="selectedShipId" type="number" min="1" />
          </div>
          <div class="row">
            <button type="button" class="primary" @click="sendPlayerCommand('Macro.Move')">
              Macro.Move
            </button>
            <button type="button" @click="sendPlayerCommand('Macro.Rotate')">
              Macro.Rotate
            </button>
            <button type="button" class="danger" @click="sendPlayerCommand('Macro.Shoot')">
              Macro.Shoot
            </button>
          </div>
        </section>

        <section class="panel stack">
          <h2>Create Game</h2>
          <div class="row">
            <button type="button" :class="{ primary: createMode === 'json' }" @click="createMode = 'json'">
              Rules JSON
            </button>
            <button type="button" :class="{ primary: createMode === 'dsl' }" @click="createMode = 'dsl'">
              Russian DSL
            </button>
          </div>

          <div class="field">
            <label for="new-game-id">Game ID (optional)</label>
            <input id="new-game-id" v-model="newGameId" placeholder="auto-generated" />
          </div>

          <template v-if="createMode === 'json'">
            <div class="row">
              <div class="field" style="flex: 1">
                <label for="thread-index">Thread Index</label>
                <input id="thread-index" v-model.number="threadIndex" type="number" min="0" />
              </div>
              <div class="field" style="flex: 1">
                <label for="command-limit">Command Limit</label>
                <input id="command-limit" v-model.number="commandLimit" type="number" min="1" />
              </div>
            </div>
            <div class="field">
              <label for="rules-json">Rules JSON</label>
              <textarea id="rules-json" v-model="rulesJson" rows="8" />
            </div>
          </template>

          <template v-else>
            <div class="field">
              <label for="dsl-text">Rules DSL (text/plain)</label>
              <textarea id="dsl-text" v-model="dslText" rows="6" />
            </div>
          </template>

          <button type="button" class="primary" @click="handleCreateGame">Create & Connect</button>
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
          />
        </section>

        <section class="panel">
          <h2>Entities ({{ entities.length }})</h2>
          <div class="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>ID</th>
                  <th>Type</th>
                  <th>Owner</th>
                  <th>Position</th>
                  <th>Angle</th>
                  <th>Fuel</th>
                  <th>Ammo</th>
                  <th>Alive</th>
                </tr>
              </thead>
              <tbody>
                <tr v-if="entities.length === 0">
                  <td colspan="8" class="muted">No entity state received yet.</td>
                </tr>
                <tr v-for="entity in entities" :key="entity.id">
                  <td class="mono">{{ entity.id }}</td>
                  <td>{{ entity.objectType }}</td>
                  <td>{{ entity.ownerId || '-' }}</td>
                  <td class="mono">[{{ entity.x }}, {{ entity.y }}]</td>
                  <td class="mono">{{ entity.angleNumerator }}/{{ entity.angleDenominator }}</td>
                  <td class="mono">{{ entity.fuel ?? '-' }}</td>
                  <td class="mono">{{ entity.ammo ?? '-' }}</td>
                  <td>
                    <span class="badge" :class="entity.isAlive ? 'ok' : 'err'">
                      {{ entity.isAlive ? 'yes' : 'no' }}
                    </span>
                  </td>
                </tr>
              </tbody>
            </table>
          </div>
        </section>

        <section class="panel">
          <h2>WebSocket Event Log</h2>
          <div class="event-log">
            <div v-if="eventLog.length === 0" class="muted">Waiting for frames...</div>
            <div v-for="(entry, index) in eventLog" :key="index">{{ entry }}</div>
          </div>
        </section>
      </div>
    </div>
  </div>
</template>
