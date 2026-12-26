<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref } from 'vue'
import { getClusterState, migrateNode, migrateThread, shutdownNode } from '../api/client'
import { useSession } from '../composables/useSession'
import type { ClusterStateDto } from '../types/api'

const session = useSession()

const node1State = ref<ClusterStateDto | null>(null)
const node2State = ref<ClusterStateDto | null>(null)
const node1Error = ref<string | null>(null)
const node2Error = ref<string | null>(null)

const targetThread = ref(1)
const snapshotPath = ref('')
const confirmShutdownUrl = ref<string | null>(null)
const notice = ref<{ kind: 'error' | 'success'; text: string } | null>(null)
let timer: number | undefined

async function poll(): Promise<void> {
  try {
    node1State.value = await getClusterState(session.state.activeNodeUrl, session.state.token)
    node1Error.value = null
  } catch (err) {
    node1State.value = null
    node1Error.value = err instanceof Error ? err.message : 'Узел недоступен'
  }

  try {
    node2State.value = await getClusterState(session.state.secondaryNodeUrl, session.state.token)
    node2Error.value = null
  } catch (err) {
    node2State.value = null
    node2Error.value = err instanceof Error ? err.message : 'Узел недоступен'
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

onMounted(() => {
  poll()
  timer = window.setInterval(poll, 2000)
})

onBeforeUnmount(() => {
  if (timer !== undefined) {
    window.clearInterval(timer)
  }
})
</script>

<template>
  <div class="stack">
    <div v-if="notice" class="notice" :class="notice.kind">{{ notice.text }}</div>

    <section class="panel row-between">
      <div class="row">
        <div class="field">
          <label for="target-thread">Целевой поток</label>
          <input id="target-thread" v-model.number="targetThread" type="number" min="0" style="width: 110px" />
        </div>
        <div class="field">
          <label for="snapshot-path">Путь снимка (необязательно)</label>
          <input id="snapshot-path" v-model="snapshotPath" placeholder="./snapshot.json" />
        </div>
      </div>
      <button type="button" @click="poll">Обновить</button>
    </section>

    <div class="grid-2">
      <section
        v-for="entry in [
          {
            label: 'Основной узел',
            url: session.state.activeNodeUrl,
            otherUrl: session.state.secondaryNodeUrl,
            state: node1State,
            error: node1Error
          },
          {
            label: 'Резервный узел',
            url: session.state.secondaryNodeUrl,
            otherUrl: session.state.activeNodeUrl,
            state: node2State,
            error: node2Error
          }
        ]"
        :key="entry.label"
        class="panel stack"
      >
        <div class="row-between">
          <div>
            <h2>{{ entry.label }}</h2>
            <div class="muted mono" style="font-size: 12px">{{ entry.url }}</div>
          </div>
          <div class="row">
            <span v-if="entry.state" class="badge ok">
              Онлайн · {{ entry.state.node_name }} · v{{ entry.state.scope_version }}
            </span>
            <span v-else class="badge err">Офлайн</span>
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
          <div class="row">
            <span class="badge" :class="entry.state.ingress_paused ? 'warn' : 'ok'">
              Приём запросов: {{ entry.state.ingress_paused ? 'пауза' : 'активен' }}
            </span>
            <span class="badge">Потоки: {{ entry.state.threads.length }}</span>
            <span class="badge">Исключения: {{ entry.state.recent_exceptions.length }}</span>
          </div>

          <div v-for="thread in entry.state.threads" :key="thread.index" class="thread-lane stack">
            <div class="row-between">
              <strong style="font-size: 13px">Поток {{ thread.index }}</strong>
              <div class="row">
                <span class="badge mono">очередь: {{ thread.queue_depth }}</span>
                <span class="badge mono">прокси: {{ thread.active_proxies }}</span>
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
                  <tr v-for="game in thread.games" :key="game.game_id">
                    <td class="mono">{{ game.game_id }}</td>
                    <td class="mono">{{ game.current_step }}</td>
                    <td class="mono">{{ game.connections_count }}</td>
                    <td>
                      <div class="row">
                        <button type="button" class="sm" @click="handleMigrateThread(entry.url, game.game_id)">
                          В поток
                        </button>
                        <button
                          type="button"
                          class="primary sm"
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
