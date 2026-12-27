<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { createGame, getReplay, loginUser } from '../api/client'
import { ensureBotAccount, TurnBasedBotClient } from '../api/botSimulation'
import { decodeEntities, GameSocketClient, type ConnectionState } from '../api/gameSocket'
import { compileRussianDslWithShips, extractActionsFromRulesJson } from '../api/rulesInspector'
import {
  buildLowFuelRulesJson,
  buildNoWeaponsRulesJson,
  buildStandardMatchRulesJson,
  RUSSIAN_DSL_PRESET
} from '../data/presets'
import { useSession } from '../composables/useSession'
import { useTheme } from '../composables/useTheme'
import type { DecodedEntity, DynamicActionSpec, PlayerCommandType, ServerFrame } from '../types/api'
import SpaceCanvas from './SpaceCanvas.vue'

const props = withDefaults(
  defineProps<{
    active?: boolean
  }>(),
  {
    active: true
  }
)

const emit = defineEmits<{
  (e: 'open-replay', gameId: string): void
}>()

const session = useSession()
const { theme } = useTheme()

type PresetKey = 'standard' | 'no-weapons' | 'low-fuel'
type TurnState = 'idle' | 'player' | 'bot'

const activePreset = ref<PresetKey>('standard')
const createMode = ref<'json' | 'dsl'>('json')
const rulesJson = ref(buildStandardMatchRulesJson(session.state.userId))
const rulesEditedManually = ref(false)
const dslText = ref(RUSSIAN_DSL_PRESET)

const activeGameId = ref('')
const botUserId = ref('')
const connectionState = ref<ConnectionState>('disconnected')
const step = ref(0)
const gameStatus = ref('idle')
const winner = ref<string | null>(null)
const gameOver = ref(false)
const entities = ref<DecodedEntity[]>([])
const activeActions = ref<DynamicActionSpec[]>(extractActionsFromRulesJson(rulesJson.value))
const turn = ref<TurnState>('idle')
const starting = ref(false)
const loggingIn = ref(false)
const notice = ref<{ kind: 'error' | 'success'; text: string } | null>(null)

const botClient = new TurnBasedBotClient()
let awaitingHumanStep: number | null = null
let awaitingBotStep: number | null = null
let botDelayTimer: ReturnType<typeof setTimeout> | null = null
let botFallbackTimer: ReturnType<typeof setTimeout> | null = null
let humanFallbackTimer: ReturnType<typeof setTimeout> | null = null

const playerOwner = computed(() => session.state.userId ?? session.state.username ?? 'player-1')

const winnerLabel = computed(() => (winner.value ? session.resolveOwnerName(winner.value) : null))

const playerShip = computed<DecodedEntity | null>(() => {
  const byOwner = entities.value.find(
    (entity) =>
      entity.ownerId === playerOwner.value && entity.objectType.toLowerCase().includes('ship')
  )
  if (byOwner) return byOwner
  return entities.value.find((entity) => String(entity.id) === '1') ?? null
})

const playerShipAngleDeg = computed(() => {
  const ship = playerShip.value
  if (!ship) return 0
  return Math.round((((ship.angleNumerator / ship.angleDenominator) * 360) % 360 + 360) % 360)
})

const playerShipFuelRatio = computed(() => {
  const ship = playerShip.value
  if (!ship || ship.fuel === null) return 0
  return Math.max(0, Math.min(100, ship.fuel))
})

const fuelBarClass = computed(() => {
  if (playerShipFuelRatio.value > 50) return 'high'
  if (playerShipFuelRatio.value >= 20) return 'mid'
  return 'low'
})

const botAliveCount = computed(() => {
  if (!botUserId.value) return 0
  return entities.value.filter(
    (entity) =>
      entity.isAlive &&
      entity.ownerId === botUserId.value &&
      entity.objectType.toLowerCase().includes('ship')
  ).length
})

const botStatusLabel = computed(() => {
  if (!activeGameId.value) return 'Ожидание'
  if (gameOver.value) return botAliveCount.value > 0 ? 'Победил' : 'Уничтожен'
  if (turn.value === 'bot') return 'Ходит...'
  if (botAliveCount.value === 0 && entities.value.length > 0) return 'Уничтожен'
  return 'Ждёт хода'
})

const actionsDisabled = computed(
  () =>
    !activeGameId.value ||
    turn.value !== 'player' ||
    gameOver.value ||
    connectionState.value !== 'connected'
)

const turnBadge = computed<{ text: string; variant: string }>(() => {
  if (gameOver.value) {
    if (!winner.value) return { text: 'Ничья', variant: 'draw' }
    if (winner.value === playerOwner.value) return { text: 'Победа!', variant: 'victory' }
    return { text: 'Поражение', variant: 'defeat' }
  }
  if (!activeGameId.value) return { text: 'Ожидание старта', variant: '' }
  if (turn.value === 'player') return { text: 'Твой ход', variant: 'player' }
  if (turn.value === 'bot') return { text: 'Ход бота...', variant: 'bot' }
  return { text: 'Ожидание', variant: '' }
})

function clearTurnTimers(): void {
  if (botDelayTimer !== null) {
    clearTimeout(botDelayTimer)
    botDelayTimer = null
  }
  if (botFallbackTimer !== null) {
    clearTimeout(botFallbackTimer)
    botFallbackTimer = null
  }
  if (humanFallbackTimer !== null) {
    clearTimeout(humanFallbackTimer)
    humanFallbackTimer = null
  }
}

function finishMatch(finalWinner: string | null, finalStep: number): void {
  clearTurnTimers()
  awaitingHumanStep = null
  awaitingBotStep = null
  step.value = finalStep
  gameStatus.value = 'finished'
  winner.value = finalWinner
  gameOver.value = true
  turn.value = 'idle'
  botClient.disconnect()
}

function scheduleBotTurn(): void {
  clearTurnTimers()
  botDelayTimer = setTimeout(() => {
    botDelayTimer = null
    if (gameOver.value || !activeGameId.value) {
      return
    }
    awaitingBotStep = step.value
    const sent = botClient.playOneTurn(entities.value, step.value, activeActions.value)
    if (!sent) {
      awaitingBotStep = null
      turn.value = 'player'
      return
    }
    botFallbackTimer = setTimeout(() => {
      botFallbackTimer = null
      awaitingBotStep = null
      if (!gameOver.value && activeGameId.value) {
        turn.value = 'player'
      }
    }, 1200)
  }, 350)
}

const socketClient = new GameSocketClient({
  onStateChange(nextState) {
    connectionState.value = nextState
  },
  onFrame(frame: ServerFrame) {
    if ('type' in frame) {
      activeGameId.value = frame.game_id
      return
    }
    if (frame.kind === 'state') {
      step.value = frame.step
      gameStatus.value = frame.status
      winner.value = frame.winner
      entities.value = decodeEntities(frame.objects)

      if (frame.status === 'finished') {
        finishMatch(frame.winner, frame.step)
        return
      }

      if (awaitingHumanStep !== null && frame.step > awaitingHumanStep && !gameOver.value) {
        awaitingHumanStep = null
        scheduleBotTurn()
        return
      }

      if (awaitingBotStep !== null && frame.step > awaitingBotStep) {
        awaitingBotStep = null
        clearTurnTimers()
        turn.value = 'player'
      }
      return
    }
    if (frame.kind === 'game_over') {
      finishMatch(frame.winner, frame.step)
      return
    }
    if (frame.kind === 'error') {
      notice.value = { kind: 'error', text: `${frame.code}: ${frame.message}` }
      if (
        turn.value === 'bot' &&
        awaitingHumanStep !== null &&
        botDelayTimer === null &&
        awaitingBotStep === null &&
        !gameOver.value
      ) {
        clearTurnTimers()
        awaitingHumanStep = null
        turn.value = 'player'
      }
    }
  },
  onMigrated(targetUrl, gameId) {
    session.setActiveNodeUrl(targetUrl)
    activeGameId.value = gameId
  },
  onError(message) {
    notice.value = { kind: 'error', text: message }
  }
})

function buildPresetRules(preset: PresetKey, primaryOwner?: string | null, secondaryOwner?: string | null): string {
  if (preset === 'no-weapons') {
    return buildNoWeaponsRulesJson(primaryOwner, secondaryOwner)
  }
  if (preset === 'low-fuel') {
    return buildLowFuelRulesJson(primaryOwner, secondaryOwner)
  }
  return buildStandardMatchRulesJson(primaryOwner, secondaryOwner)
}

function selectPreset(preset: PresetKey): void {
  activePreset.value = preset
  createMode.value = 'json'
  rulesEditedManually.value = false
  rulesJson.value = buildPresetRules(preset, session.state.userId)
}

async function handleLoginAdmin(): Promise<void> {
  notice.value = null
  loggingIn.value = true
  try {
    const auth = await loginUser(session.state.activeNodeUrl, 'admin', 'admin123')
    session.setAuth(auth)
    notice.value = { kind: 'success', text: `Выполнен вход: ${auth.username}.` }
  } catch (err) {
    notice.value = {
      kind: 'error',
      text: err instanceof Error ? err.message : 'Не удалось войти как admin'
    }
  } finally {
    loggingIn.value = false
  }
}

async function loadMatchActions(gameId: string, fallbackJson: string): Promise<DynamicActionSpec[]> {
  try {
    const replay = await getReplay(session.state.activeNodeUrl, gameId, session.state.token)
    const extracted = extractActionsFromRulesJson(replay.initial_snapshot?.rules_config)
    if (extracted.length > 0) {
      return extracted
    }
  } catch {
  }
  return extractActionsFromRulesJson(fallbackJson)
}

async function handleStartGame(): Promise<void> {
  notice.value = null
  starting.value = true
  clearTurnTimers()
  awaitingHumanStep = null
  awaitingBotStep = null
  botClient.disconnect()
  socketClient.disconnect()
  entities.value = []
  step.value = 0
  gameStatus.value = 'idle'
  winner.value = null
  gameOver.value = false
  turn.value = 'idle'

  try {
    const baseUrl = session.state.activeNodeUrl
    const nova = await ensureBotAccount(baseUrl, 'bot-nova', 'BotNova!234')
    botUserId.value = nova.user_id

    let createdGameId: string
    let resolvedActions: DynamicActionSpec[]

    if (createMode.value === 'dsl') {
      const compiledRules = compileRussianDslWithShips(dslText.value, playerOwner.value, nova.user_id)
      const created = await createGame(
        baseUrl,
        {
          game_id: null,
          rules_json: compiledRules,
          thread_index: 0,
          command_limit: 1000
        },
        session.state.token
      )
      createdGameId = created.game_id
      resolvedActions = await loadMatchActions(createdGameId, compiledRules)
    } else {
      const matchRules = rulesEditedManually.value
        ? rulesJson.value
        : buildPresetRules(activePreset.value, playerOwner.value, nova.user_id)
      const created = await createGame(
        baseUrl,
        {
          game_id: null,
          rules_json: matchRules,
          thread_index: 0,
          command_limit: 1000
        },
        session.state.token
      )
      createdGameId = created.game_id
      resolvedActions = extractActionsFromRulesJson(matchRules)
    }

    activeGameId.value = createdGameId
    activeActions.value = resolvedActions
    socketClient.connect({
      baseUrl,
      gameId: createdGameId,
      mode: 'player',
      token: session.state.token
    })
    botClient.connect(baseUrl, createdGameId, nova.user_id, nova.token)
    turn.value = 'player'
  } catch (err) {
    activeGameId.value = ''
    notice.value = {
      kind: 'error',
      text: err instanceof Error ? err.message : 'Не удалось начать игру'
    }
  } finally {
    starting.value = false
  }
}

function sendPlayerCommand(commandType: PlayerCommandType): void {
  if (actionsDisabled.value) {
    return
  }
  notice.value = null
  const currentStep = step.value
  const itemId = Number(playerShip.value?.id ?? 1)
  const sent = socketClient.sendCommand({
    id: `${Date.now()}-${Math.random().toString(16).slice(2, 8)}`,
    type: commandType,
    game_item_id: Number.isFinite(itemId) ? itemId : 1,
    game_id: activeGameId.value,
    player_id: playerOwner.value,
    step: currentStep
  })
  if (!sent) {
    notice.value = { kind: 'error', text: 'Соединение не готово.' }
    return
  }
  awaitingHumanStep = currentStep
  turn.value = 'bot'
  if (humanFallbackTimer !== null) {
    clearTimeout(humanFallbackTimer)
  }
  humanFallbackTimer = setTimeout(() => {
    humanFallbackTimer = null
    if (awaitingHumanStep === currentStep && !gameOver.value && activeGameId.value) {
      awaitingHumanStep = null
      turn.value = 'player'
      notice.value = {
        kind: 'error',
        text: 'Команда не выполнена сервером (проверьте топливо, боезапас или правила).'
      }
    }
  }, 1500)
}

function findActionForIntent(intent: 'move' | 'rotate' | 'shoot'): DynamicActionSpec | undefined {
  const byIntent = activeActions.value.find((a) => a.intent === intent)
  if (byIntent) return byIntent
  const fallback =
    intent === 'move' ? 'Macro.Move' : intent === 'rotate' ? 'Macro.Rotate' : 'Macro.Shoot'
  return activeActions.value.find((a) => a.commandType === fallback)
}

function onKeyDown(event: KeyboardEvent): void {
  if (!props.active || actionsDisabled.value) {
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
    const action = findActionForIntent('move')
    if (action) {
      event.preventDefault()
      sendPlayerCommand(action.commandType)
    }
  } else if (key === 'r' || key === 'к') {
    const action = findActionForIntent('rotate')
    if (action) {
      event.preventDefault()
      sendPlayerCommand(action.commandType)
    }
  } else if (event.code === 'Space' || event.key === ' ') {
    const action = findActionForIntent('shoot')
    if (action) {
      event.preventDefault()
      sendPlayerCommand(action.commandType)
    }
  }
}

watch(
  () => session.state.userId,
  () => {
    if (!rulesEditedManually.value) {
      rulesJson.value = buildPresetRules(activePreset.value, session.state.userId)
    }
  }
)

onMounted(() => {
  window.addEventListener('keydown', onKeyDown)
})

onBeforeUnmount(() => {
  clearTurnTimers()
  window.removeEventListener('keydown', onKeyDown)
  botClient.disconnect()
  socketClient.disconnect()
})
</script>

<template>
  <div class="stack">
    <div v-if="!session.isAuthenticated.value" class="quick-start-inline row-between">
      <span class="subtle" style="font-size: 13px">Войдите, чтобы запускать матчи.</span>
      <button type="button" class="primary" :disabled="loggingIn" @click="handleLoginAdmin">
        Войти как admin
      </button>
    </div>

    <div v-if="notice" class="notice" :class="notice.kind">{{ notice.text }}</div>

    <section class="panel stack">
      <div class="play-topbar">
        <div class="segmented" role="group" aria-label="Сценарий боя">
          <button
            type="button"
            :class="{ active: activePreset === 'standard' && createMode === 'json' }"
            @click="selectPreset('standard')"
          >
            Стандартный бой
          </button>
          <button
            type="button"
            :class="{ active: activePreset === 'no-weapons' && createMode === 'json' }"
            @click="selectPreset('no-weapons')"
          >
            Без оружия
          </button>
          <button
            type="button"
            :class="{ active: activePreset === 'low-fuel' && createMode === 'json' }"
            @click="selectPreset('low-fuel')"
          >
            Мало топлива
          </button>
        </div>

        <button
          type="button"
          :class="{ primary: session.isAuthenticated.value && (!activeGameId || gameOver) }"
          :disabled="starting"
          @click="handleStartGame"
        >
          {{ activeGameId ? 'Новая игра' : 'Начать игру' }}
        </button>
      </div>

      <details class="details-panel">
        <summary>Свои правила</summary>
        <div class="details-body">
          <div class="segmented" role="group" aria-label="Формат правил">
            <button
              type="button"
              :class="{ active: createMode === 'json' }"
              @click="createMode = 'json'"
            >
              JSON
            </button>
            <button
              type="button"
              :class="{ active: createMode === 'dsl' }"
              @click="createMode = 'dsl'"
            >
              Русский DSL
            </button>
          </div>

          <div v-if="createMode === 'json'" class="field">
            <label for="play-rules-json">Правила JSON</label>
            <textarea
              id="play-rules-json"
              v-model="rulesJson"
              rows="7"
              @input="rulesEditedManually = true"
            />
          </div>

          <div v-else class="field">
            <label for="play-dsl-text">Сценарий на русском DSL</label>
            <textarea id="play-dsl-text" v-model="dslText" rows="6" />
          </div>
        </div>
      </details>
    </section>

    <div class="play-layout">
      <SpaceCanvas
        :entities="entities"
        :step="step"
        :status="gameStatus"
        :winner="winner"
        :winner-label="winnerLabel"
        :game-over="gameOver"
        :selected-entity-id="playerShip?.id ?? 1"
        :empty-hint="activeGameId ? '' : 'Выберите сценарий и нажмите «Начать игру».'"
        :theme="theme"
      >
        <template #header-left>
          <span v-if="activeGameId" class="turn-badge" :class="turnBadge.variant">{{ turnBadge.text }}</span>
        </template>
      </SpaceCanvas>

      <aside class="panel sidebar-panel">
        <div class="section-block">
          <div class="row-between">
            <h2>Ваш ход</h2>
            <span v-if="activeGameId && playerShip" class="mono" style="font-size: 12px; color: var(--cobalt)">
              Корабль #{{ playerShip.id }}
            </span>
          </div>
          <div v-if="activeActions.length === 0" class="muted" style="font-size: 13px">
            Действия не заданы.
          </div>
          <div v-else class="action-list">
            <button
              v-for="action in activeActions"
              :key="action.commandType"
              type="button"
              class="action-btn"
              :class="
                action.variant === 'primary' && activeGameId && !gameOver
                  ? 'primary'
                  : action.variant === 'danger'
                    ? 'danger'
                    : ''
              "
              :disabled="actionsDisabled"
              @click="sendPlayerCommand(action.commandType)"
            >
              <span>{{ action.label }}</span>
              <span v-if="action.hotkey" class="hotkey-badge">{{ action.hotkey }}</span>
            </button>
          </div>
        </div>

        <div v-if="activeGameId && playerShip" class="section-block">
          <div class="row-between">
            <h2>Ваш корабль</h2>
            <span v-if="!playerShip.isAlive" class="badge err">Уничтожен</span>
            <span v-else class="mono muted" style="font-size: 12px">{{ session.resolveOwnerName(playerOwner) }}</span>
          </div>

          <div class="stack-sm">
            <div class="row-between" style="font-size: 12px">
              <span class="muted">Топливо</span>
              <strong class="mono">{{ playerShip.fuel ?? '—' }}</strong>
            </div>
            <div class="fuel-track">
              <div class="fuel-fill" :class="fuelBarClass" :style="{ width: `${playerShipFuelRatio}%` }" />
            </div>
          </div>

          <div class="kv-grid">
            <div class="kv-cell">
              <span class="kv-k">Боезапас</span>
              <span class="kv-v">{{ playerShip.ammo ?? '—' }}</span>
            </div>
            <div class="kv-cell">
              <span class="kv-k">Угол</span>
              <span class="kv-v">{{ playerShipAngleDeg }}°</span>
            </div>
            <div class="kv-cell full">
              <span class="kv-k">Позиция</span>
              <span class="kv-v">({{ playerShip.x }}, {{ playerShip.y }})</span>
            </div>
          </div>

          <div
            v-if="Object.keys(playerShip.extraProperties).length > 0"
            class="row"
            style="gap: 8px"
          >
            <span
              v-for="(val, key) in playerShip.extraProperties"
              :key="key"
              class="mono muted"
              style="font-size: 12px"
            >
              {{ key }}: {{ val }}
            </span>
          </div>
        </div>

        <div v-if="activeGameId" class="section-block">
          <h2>Соперник</h2>
          <div class="enemy-row">
            <div>
              <div class="enemy-name">{{ session.resolveOwnerName(botUserId) }}</div>
              <div class="enemy-sub">В строю: {{ botAliveCount }}</div>
            </div>
            <span class="enemy-state">{{ botStatusLabel }}</span>
          </div>
        </div>

        <div v-if="activeGameId" class="section-block sidebar-footer">
          <button type="button" style="width: 100%" @click="emit('open-replay', activeGameId)">
            Смотреть реплей
          </button>
        </div>
      </aside>
    </div>
  </div>
</template>
