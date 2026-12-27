<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import {
  branchReplay,
  buildReplayViewerUrl,
  createDemoReplay,
  getReplay,
  getReplayFrames,
  listGames
} from '../api/client'
import { decodeSnapshotEntities } from '../api/gameSocket'
import { useSession } from '../composables/useSession'
import { useTheme } from '../composables/useTheme'
import type { GameSummaryDto, MatchReplay, ReplayFrame } from '../types/api'
import SpaceCanvas from './SpaceCanvas.vue'

const props = defineProps<{
  initialGameId?: string | null
}>()

const emit = defineEmits<{
  (e: 'open-arena', gameId: string): void
}>()

const session = useSession()
const { theme } = useTheme()

const games = ref<GameSummaryDto[]>([])
const loadGameId = ref('')
const replayJsonInput = ref('')
const currentReplay = ref<MatchReplay | null>(null)
const currentReplayJson = ref('')
const frames = ref<ReplayFrame[]>([])
const currentIndex = ref(0)
const isPlaying = ref(false)
const speed = ref<number>(1)
const loading = ref(false)
const notice = ref<{ kind: 'error' | 'success'; text: string } | null>(null)

const branchGameId = ref('')
const branchRulesOverride = ref('')
const branchedGameId = ref<string | null>(null)

let playTimer: number | undefined

const viewerUrl = computed(() => buildReplayViewerUrl(session.state.activeNodeUrl))

const currentFrame = computed<ReplayFrame | null>(() => {
  if (frames.value.length === 0) {
    return null
  }
  const safeIdx = Math.max(0, Math.min(frames.value.length - 1, currentIndex.value))
  return frames.value[safeIdx]
})

const currentEntities = computed(() => {
  if (!currentFrame.value) {
    return []
  }
  return decodeSnapshotEntities(currentFrame.value.snapshot)
})

const maxIndex = computed(() => Math.max(0, frames.value.length - 1))

function stopPlayback(): void {
  isPlaying.value = false
  if (playTimer !== undefined) {
    window.clearInterval(playTimer)
    playTimer = undefined
  }
}

function startPlayback(): void {
  if (frames.value.length <= 1) {
    return
  }
  if (currentIndex.value >= maxIndex.value) {
    currentIndex.value = 0
  }
  stopPlayback()
  isPlaying.value = true
  const intervalMs = Math.max(120, Math.round(700 / speed.value))
  playTimer = window.setInterval(() => {
    if (currentIndex.value < maxIndex.value) {
      currentIndex.value += 1
    } else {
      stopPlayback()
    }
  }, intervalMs)
}

function togglePlay(): void {
  if (isPlaying.value) {
    stopPlayback()
  } else {
    startPlayback()
  }
}

function stepPrev(): void {
  stopPlayback()
  if (currentIndex.value > 0) {
    currentIndex.value -= 1
  }
}

function stepNext(): void {
  stopPlayback()
  if (currentIndex.value < maxIndex.value) {
    currentIndex.value += 1
  }
}

function setSpeed(nextSpeed: number): void {
  speed.value = nextSpeed
  if (isPlaying.value) {
    startPlayback()
  }
}

async function refreshGames(): Promise<void> {
  try {
    games.value = await listGames(session.state.activeNodeUrl, session.state.token)
  } catch {
    return
  }
}

async function loadFramesFromReplay(replay: MatchReplay, label: string): Promise<void> {
  const serialized = JSON.stringify(replay)
  currentReplay.value = replay
  currentReplayJson.value = serialized
  replayJsonInput.value = JSON.stringify(replay, null, 2)
  const response = await getReplayFrames(
    session.state.activeNodeUrl,
    serialized,
    undefined,
    undefined,
    session.state.token
  )
  frames.value = response.frames
  currentIndex.value = 0
  stopPlayback()
  const baseId = replay.initial_snapshot.game_id || 'match'
  branchGameId.value = `${baseId}-branch-${Math.floor(Date.now() / 1000) % 10000}`
  branchedGameId.value = null
  notice.value = {
    kind: 'success',
    text: `Загружен реплей «${label}» (${response.frames.length} кадров).`
  }
}

async function handleLoadById(targetId?: string): Promise<void> {
  const id = (targetId ?? loadGameId.value).trim()
  if (!id) {
    notice.value = { kind: 'error', text: 'Укажите идентификатор матча.' }
    return
  }
  loadGameId.value = id
  loading.value = true
  notice.value = null
  try {
    const replay = await getReplay(session.state.activeNodeUrl, id, session.state.token)
    await loadFramesFromReplay(replay, id)
  } catch (err) {
    notice.value = {
      kind: 'error',
      text: err instanceof Error ? err.message : 'Не удалось загрузить реплей'
    }
  } finally {
    loading.value = false
  }
}

async function handleLoadDemo(): Promise<void> {
  loading.value = true
  notice.value = null
  try {
    const replay = await createDemoReplay(session.state.activeNodeUrl, session.state.token)
    loadGameId.value = replay.initial_snapshot.game_id || 'demo-match'
    await loadFramesFromReplay(replay, loadGameId.value)
  } catch (err) {
    notice.value = {
      kind: 'error',
      text: err instanceof Error ? err.message : 'Не удалось создать демо-матч'
    }
  } finally {
    loading.value = false
  }
}

async function handleLoadFromJson(): Promise<void> {
  const raw = replayJsonInput.value.trim()
  if (!raw) {
    notice.value = { kind: 'error', text: 'Вставьте JSON реплея.' }
    return
  }
  loading.value = true
  notice.value = null
  try {
    const parsed = JSON.parse(raw) as MatchReplay
    await loadFramesFromReplay(parsed, parsed.initial_snapshot?.game_id || 'JSON')
  } catch (err) {
    notice.value = {
      kind: 'error',
      text: err instanceof Error ? err.message : 'Некорректный JSON реплея'
    }
  } finally {
    loading.value = false
  }
}

async function handleBranch(): Promise<void> {
  if (!currentReplayJson.value) {
    notice.value = { kind: 'error', text: 'Сначала загрузите реплей.' }
    return
  }
  const newId = branchGameId.value.trim()
  if (!newId) {
    notice.value = { kind: 'error', text: 'Укажите ID нового матча для ветвления.' }
    return
  }
  loading.value = true
  notice.value = null
  try {
    const step = currentFrame.value?.step ?? 0
    await branchReplay(
      session.state.activeNodeUrl,
      currentReplayJson.value,
      newId,
      step,
      branchRulesOverride.value.trim() || undefined,
      session.state.token
    )
    branchedGameId.value = newId
    notice.value = {
      kind: 'success',
      text: `Создана ветка «${newId}» с шага ${step}.`
    }
    await refreshGames()
  } catch (err) {
    notice.value = {
      kind: 'error',
      text: err instanceof Error ? err.message : 'Не удалось выполнить ветвление'
    }
  } finally {
    loading.value = false
  }
}

function formatCommandSummary(frame: ReplayFrame): string {
  if (!frame.command) {
    return 'Начальное состояние'
  }
  const cmdType = frame.command.type ?? 'Команда'
  const item = frame.command.game_item_id !== undefined ? ` #${frame.command.game_item_id}` : ''
  return `${cmdType}${item}`
}

watch(
  () => props.initialGameId,
  (nextId) => {
    if (nextId && nextId.trim()) {
      handleLoadById(nextId.trim())
    }
  }
)

watch(
  () => session.state.activeNodeUrl,
  () => {
    refreshGames()
  }
)

onMounted(() => {
  refreshGames()
  if (props.initialGameId && props.initialGameId.trim()) {
    handleLoadById(props.initialGameId.trim())
  }
})

onBeforeUnmount(() => {
  stopPlayback()
})
</script>

<template>
  <div class="stack">
    <div v-if="notice" class="notice" :class="notice.kind">{{ notice.text }}</div>

    <div class="grid-replay">
      <div class="stack">
        <section class="panel stack">
          <div class="row-between">
            <h2>Источник реплея</h2>
            <a :href="viewerUrl" target="_blank" rel="noopener noreferrer" class="btn-link sm">
              Открыть встроенный просмотрщик
            </a>
          </div>

          <button
            type="button"
            :class="{ primary: frames.length === 0 }"
            :disabled="loading"
            @click="handleLoadDemo"
          >
            Загрузить демо-матч
          </button>

          <div class="field">
            <label for="replay-game-id">ID матча</label>
            <div class="row" style="flex-wrap: nowrap">
              <input
                id="replay-game-id"
                v-model="loadGameId"
                placeholder="demo-match"
                style="flex: 1; min-width: 0"
                @keyup.enter="handleLoadById()"
              />
              <button type="button" :disabled="loading" @click="handleLoadById()">Загрузить</button>
            </div>
          </div>

          <div v-if="games.length > 0" class="stack-sm">
            <span class="muted" style="font-size: 12px">Активные матчи</span>
            <div class="row">
              <button
                v-for="game in games"
                :key="game.game_id"
                type="button"
                class="chip mono"
                @click="handleLoadById(game.game_id)"
              >
                {{ game.game_id }}
              </button>
            </div>
          </div>

          <details class="details-panel">
            <summary>Загрузить из JSON</summary>
            <div class="details-body">
              <div class="field">
                <label for="replay-json-input">JSON реплея</label>
                <textarea
                  id="replay-json-input"
                  v-model="replayJsonInput"
                  rows="5"
                  placeholder='{"schema_version": 1, "initial_snapshot": ..., "commands": [...]}'
                />
              </div>
              <button type="button" :disabled="loading" @click="handleLoadFromJson">
                Применить JSON
              </button>
            </div>
          </details>
        </section>

        <section v-if="currentReplay" class="panel stack">
          <h2>Ветвление («Что если»)</h2>
          <div class="field">
            <label for="branch-game-id">ID нового матча</label>
            <input id="branch-game-id" v-model="branchGameId" placeholder="match-branch-1" />
          </div>
          <div class="field">
            <label for="branch-rules-override">Переопределение правил (JSON)</label>
            <textarea
              id="branch-rules-override"
              v-model="branchRulesOverride"
              rows="4"
              placeholder='{"MoveFuelCost": 0}'
            />
          </div>
          <button type="button" :disabled="loading" @click="handleBranch">
            Создать ветку с шага {{ currentFrame?.step ?? 0 }}
          </button>
          <button
            v-if="branchedGameId"
            type="button"
            @click="emit('open-arena', branchedGameId)"
          >
            Открыть в «Матчах»
          </button>
        </section>
      </div>

      <div class="stack">
        <SpaceCanvas
          :entities="currentEntities"
          :step="currentFrame?.step ?? 0"
          :status="currentFrame?.snapshot.is_game_over ? 'finished' : 'replay'"
          :winner="currentFrame?.snapshot.winner_player_id ?? null"
          :winner-label="currentFrame?.snapshot.winner_player_id ? session.resolveOwnerName(currentFrame.snapshot.winner_player_id) : null"
          :game-over="Boolean(currentFrame?.snapshot.is_game_over)"
          :hide-status="true"
          :empty-hint="frames.length === 0 ? 'Загрузите демо-матч или укажите ID матча.' : ''"
          :theme="theme"
        />

        <div class="panel timeline-bar">
          <div class="row-between">
            <div class="row">
              <button type="button" :disabled="frames.length === 0 || currentIndex === 0" @click="stepPrev">
                Шаг назад
              </button>
              <button
                type="button"
                :class="{ primary: frames.length > 1 }"
                :disabled="frames.length <= 1"
                @click="togglePlay"
              >
                {{ isPlaying ? 'Пауза' : 'Воспроизвести' }}
              </button>
              <button
                type="button"
                :disabled="frames.length === 0 || currentIndex >= maxIndex"
                @click="stepNext"
              >
                Шаг вперёд
              </button>
            </div>

            <div class="row">
              <span class="mono subtle" style="font-size: 12px">
                Шаг {{ currentFrame?.step ?? 0 }} из {{ frames.length > 0 ? frames[maxIndex].step : 0 }}
              </span>
              <div class="segmented" role="group" aria-label="Скорость воспроизведения">
                <button
                  v-for="s in [0.5, 1, 2, 4]"
                  :key="s"
                  type="button"
                  :class="{ active: speed === s }"
                  @click="setSpeed(s)"
                >
                  {{ s }}×
                </button>
              </div>
            </div>
          </div>

          <input
            v-model.number="currentIndex"
            type="range"
            :min="0"
            :max="maxIndex"
            :disabled="frames.length === 0"
            aria-label="Шкала времени реплея"
            @input="stopPlayback"
          />
        </div>

        <section v-if="frames.length > 0" class="panel stack">
          <div class="row-between">
            <h2>Журнал команд ({{ frames.length }})</h2>
            <span class="muted mono" style="font-size: 12px">
              Кадр {{ currentIndex + 1 }} / {{ frames.length }}
            </span>
          </div>
          <div class="event-log">
            <button
              v-for="(frame, idx) in frames"
              :key="`${frame.step}-${idx}`"
              type="button"
              class="command-log-item"
              :class="{ active: idx === currentIndex }"
              @click="stopPlayback(); currentIndex = idx"
            >
              <span class="command-log-main">
                <span class="mono muted">#{{ frame.step }}</span>
                <span>{{ formatCommandSummary(frame) }}</span>
              </span>
              <span class="muted">{{ Object.keys(frame.snapshot.items ?? {}).length }} об.</span>
            </button>
          </div>
        </section>
      </div>
    </div>
  </div>
</template>
