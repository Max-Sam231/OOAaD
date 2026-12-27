<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { getClusterState, listGames, migrateNode, migrateThread, shutdownNode } from '../api/client'
import { useSession } from '../composables/useSession'
import type { ClusterStateDto, GameSummaryDto } from '../types/api'

const props = withDefaults(
  defineProps<{
    active?: boolean
  }>(),
  {
    active: true
  }
)

interface ResolvedThreadGame {
  game_id: string
  current_step: number | string
  connections_count: number | string
}

const session = useSession()

const node1State = ref<ClusterStateDto | null>(null)
const node2State = ref<ClusterStateDto | null>(null)
const node1Games = ref<Record<string, GameSummaryDto>>({})
const node2Games = ref<Record<string, GameSummaryDto>>({})
const node1Error = ref<string | null>(null)
const node2Error = ref<string | null>(null)

const targetThread = ref(1)
const snapshotPath = ref('')
const confirmShutdownUrl = ref<string | null>(null)
const notice = ref<{ kind: 'error' | 'success'; text: string } | null>(null)
let timer: number | undefined

const nodeEntries = computed(() => [
  {
    label: 'Основной узел',
    url: session.state.activeNodeUrl,
    otherUrl: session.state.secondaryNodeUrl,
    state: node1State.value,
    gamesMap: node1Games.value,
    error: node1Error.value
  },
  {
    label: 'Резервный узел',
    url: session.state.secondaryNodeUrl,
    otherUrl: session.state.activeNodeUrl,
    state: node2State.value,
    gamesMap: node2Games.value,
    error: node2Error.value
  }
])

function formatShortId(gameId: string): string {
  if (gameId.length <= 16) {
    return gameId
  }
  return `${gameId.slice(0, 8)}…${gameId.slice(-4)}`
}

function indexGames(games: GameSummaryDto[]): Record<string, GameSummaryDto> {
  const map: Record<string, GameSummaryDto> = {}
  for (const game of games) {
    map[game.game_id] = game
  }
  return map
}

function resolveThreadGame(
  raw: string | GameSummaryDto,
  gamesMap: Record<string, GameSummaryDto>
): ResolvedThreadGame {
  if (typeof raw === 'string') {
    const details = gamesMap[raw]
    return {
      game_id: raw,
      current_step: details ? details.current_step : '—',
      connections_count: details ? details.connections_count : '—'
    }
  }
  return {
    game_id: raw.game_id,
    current_step: raw.current_step,
    connections_count: raw.connections_count
  }
}

async function pollNode(url: string): Promise<{
  state: ClusterStateDto
  games: Record<string, GameSummaryDto>
}> {
  const [clusterState, gamesList] = await Promise.all([
    getClusterState(url, session.state.token),
    listGames(url, session.state.token).catch(() => [] as GameSummaryDto[])
  ])
  return {
    state: clusterState,
    games: indexGames(gamesList)
  }
}

async function poll(): Promise<void> {
  try {
    const res = await pollNode(session.state.activeNodeUrl)
    node1State.value = res.state
    node1Games.value = res.games
    node1Error.value = null
  } catch (err) {
    node1State.value = null
    node1Games.value = {}
    node1Error.value = err instanceof Error ? err.message : 'Узел недоступен'
  }

  try {
    const res = await pollNode(session.state.secondaryNodeUrl)
    node2State.value = res.state
    node2Games.value = res.games
    node2Error.value = null
  } catch (err) {
    node2State.value = null
    node2Games.value = {}
    node2Error.value = err instanceof Error ? err.message : 'Узел недоступен'
  }
}

function startPolling(): void {
  stopPolling()
  void poll()
  timer = window.setInterval(() => {
    void poll()
  }, 2000)
}

function stopPolling(): void {
  if (timer !== undefined) {
    window.clearInterval(timer)
    timer = undefined
  }
}

async function handleMigrateThread(nodeUrl: string, gameId: string): Promise<void> {
  if (!session.state.token) {
    notice.value = { kind: 'error', text: 'Требуется вход администратора.' }
    return
  }
  notice.value = null
  try {
    await migrateThread(nodeUrl, gameId, Number(targetThread.value), session.state.token)
    notice.value = { kind: 'success', text: `Матч ${gameId} перенесён в поток ${targetThread.value}.` }
    await poll()
  } catch (err) {
    notice.value = { kind: 'error', text: err instanceof Error ? err.message : 'Ошибка миграции потока' }
  }
}

async function handleMigrateNode(sourceUrl: string, targetUrl: string, gameId: string): Promise<void> {
  if (!session.state.token) {
    notice.value = { kind: 'error', text: 'Требуется вход администратора.' }
    return
  }
  notice.value = null
  try {
    await migrateNode(sourceUrl, gameId, targetUrl, session.state.token)
    notice.value = { kind: 'success', text: `Матч ${gameId} перенесён на ${targetUrl}.` }
    await poll()
  } catch (err) {
    notice.value = { kind: 'error', text: err instanceof Error ? err.message : 'Ошибка миграции узла' }
  }
}

async function handleShutdown(nodeUrl: string): Promise<void> {
  if (!session.state.token) {
    notice.value = { kind: 'error', text: 'Требуется вход администратора.' }
    return
  }
  notice.value = null
  try {
    await shutdownNode(nodeUrl, snapshotPath.value || undefined, session.state.token)
    notice.value = { kind: 'success', text: `Запрошена остановка узла ${nodeUrl}.` }
    confirmShutdownUrl.value = null
    await poll()
  } catch (err) {
    notice.value = { kind: 'error', text: err instanceof Error ? err.message : 'Ошибка остановки узла' }
  }
}

watch(
  () => props.active,
  (isActive) => {
    if (isActive) {
      startPolling()
    } else {
      stopPolling()
    }
  }
)

watch(
  () => [session.state.activeNodeUrl, session.state.secondaryNodeUrl],
  () => {
    if (props.active) {
      void poll()
    }
  }
)

onMounted(() => {
  if (props.active) {
    startPolling()
  }
})

onBeforeUnmount(() => {
  stopPolling()
})
</script>

<template>
  <div class="stack">
    <div v-if="notice" class="notice" :class="notice.kind">{{ notice.text }}</div>

    <section class="panel row-between">
      <div class="row">
        <div class="field">
          <label for="target-thread">Целевой поток</label>
          <input id="target-thread" v-model.number="targetThread" type="number" min="0" style="width: 112px" />
        </div>
        <div class="field">
          <label for="snapshot-path">Путь снимка</label>
          <input id="snapshot-path" v-model="snapshotPath" placeholder="./snapshot.json" />
        </div>
      </div>
      <button type="button" @click="poll">Обновить</button>
    </section>

    <div class="grid-2">
      <section v-for="entry in nodeEntries" :key="entry.label" class="panel stack">
        <div class="row-between">
          <div class="stack-sm" style="gap: 2px">
            <h2>{{ entry.state?.node_name ?? entry.label }}</h2>
            <div class="meta-inline muted mono" style="font-size: 12px">
              <span>{{ entry.url }}</span>
              <span v-if="entry.state">scope v{{ entry.state.scope_version }}</span>
            </div>
          </div>
          <div class="row">
            <span v-if="!entry.state" class="badge err">Офлайн</span>
            <button
              v-if="confirmShutdownUrl !== entry.url"
              type="button"
              class="danger sm"
              @click="confirmShutdownUrl = entry.url"
            >
              Снимок и стоп
            </button>
          </div>
        </div>

        <div v-if="confirmShutdownUrl === entry.url" class="notice error row-between">
          <span>Подтвердить остановку {{ entry.url }}?</span>
          <div class="row">
            <button type="button" class="danger sm" @click="handleShutdown(entry.url)">Подтвердить</button>
            <button type="button" class="sm" @click="confirmShutdownUrl = null">Отмена</button>
          </div>
        </div>

        <div v-if="entry.error" class="notice error">{{ entry.error }}</div>

        <template v-if="entry.state">
          <div class="meta-inline" style="font-size: 12px">
            <span class="muted">Потоки: {{ entry.state.threads.length }}</span>
            <span v-if="entry.state.ingress_paused" class="badge warn">Приём на паузе</span>
            <span v-if="entry.state.recent_exceptions.length > 0" class="badge err">
              Исключения: {{ entry.state.recent_exceptions.length }}
            </span>
          </div>

          <div v-for="thread in entry.state.threads" :key="thread.index" class="thread-lane stack">
            <div class="row-between">
              <strong style="font-size: 13px">Поток {{ thread.index }}</strong>
              <div class="meta-inline mono" style="font-size: 12px">
                <span :class="thread.queue_depth > 0 ? 'badge warn' : 'muted'">
                  очередь {{ thread.queue_depth }}
                </span>
                <span :class="thread.active_proxies > 0 ? 'badge warn' : 'muted'">
                  прокси {{ thread.active_proxies }}
                </span>
              </div>
            </div>

            <div v-if="thread.games.length === 0" class="muted" style="font-size: 12px">
              На этом потоке нет матчей.
            </div>
            <div v-else class="table-wrap">
              <table>
                <thead>
                  <tr>
                    <th>ID матча</th>
                    <th>Шаг</th>
                    <th>Подкл.</th>
                    <th>Действия</th>
                  </tr>
                </thead>
                <tbody>
                  <tr
                    v-for="game in thread.games.map((g) => resolveThreadGame(g, entry.gamesMap))"
                    :key="game.game_id"
                  >
                    <td class="mono" :title="game.game_id">{{ formatShortId(game.game_id) }}</td>
                    <td class="mono">{{ game.current_step }}</td>
                    <td class="mono">{{ game.connections_count }}</td>
                    <td>
                      <div class="row" style="flex-wrap: nowrap; gap: 6px">
                        <button type="button" class="sm" @click="handleMigrateThread(entry.url, game.game_id)">
                          В поток
                        </button>
                        <button
                          type="button"
                          class="sm"
                          @click="handleMigrateNode(entry.url, entry.otherUrl, game.game_id)"
                        >
                          На узел
                        </button>
                      </div>
                    </td>
                  </tr>
                </tbody>
              </table>
            </div>
          </div>
        </template>
      </section>
    </div>
  </div>
</template>
