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
    node1Error.value = err instanceof Error ? err.message : 'Unreachable'
  }

  try {
    node2State.value = await getClusterState(session.state.secondaryNodeUrl, session.state.token)
    node2Error.value = null
  } catch (err) {
    node2State.value = null
    node2Error.value = err instanceof Error ? err.message : 'Unreachable'
  }
}

async function handleMigrateThread(nodeUrl: string, gameId: string): Promise<void> {
  if (!session.state.token) {
    notice.value = { kind: 'error', text: 'Admin login required.' }
    return
  }
  notice.value = null
  try {
    await migrateThread(nodeUrl, gameId, Number(targetThread.value), session.state.token)
    notice.value = { kind: 'success', text: `Migrated ${gameId} to thread ${targetThread.value}.` }
    await poll()
  } catch (err) {
    notice.value = { kind: 'error', text: err instanceof Error ? err.message : 'Thread migration failed' }
  }
}

async function handleMigrateNode(sourceUrl: string, targetUrl: string, gameId: string): Promise<void> {
  if (!session.state.token) {
    notice.value = { kind: 'error', text: 'Admin login required.' }
    return
  }
  notice.value = null
  try {
    await migrateNode(sourceUrl, gameId, targetUrl, session.state.token)
    notice.value = { kind: 'success', text: `Migrated ${gameId} from ${sourceUrl} to ${targetUrl}.` }
    await poll()
  } catch (err) {
    notice.value = { kind: 'error', text: err instanceof Error ? err.message : 'Node migration failed' }
  }
}

async function handleShutdown(nodeUrl: string): Promise<void> {
  if (!session.state.token) {
    notice.value = { kind: 'error', text: 'Admin login required.' }
    return
  }
  notice.value = null
  try {
    await shutdownNode(nodeUrl, snapshotPath.value || undefined, session.state.token)
    notice.value = { kind: 'success', text: `Shutdown requested for ${nodeUrl}.` }
    confirmShutdownUrl.value = null
    await poll()
  } catch (err) {
    notice.value = { kind: 'error', text: err instanceof Error ? err.message : 'Shutdown failed' }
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

    <section class="panel row" style="justify-content: space-between">
      <div class="row">
        <div class="field">
          <label for="target-thread">Target Thread Index</label>
          <input id="target-thread" v-model.number="targetThread" type="number" min="0" style="width: 110px" />
        </div>
        <div class="field">
          <label for="snapshot-path">Snapshot Path (optional)</label>
          <input id="snapshot-path" v-model="snapshotPath" placeholder="./snapshot.json" />
        </div>
      </div>
      <button type="button" @click="poll">Refresh Now</button>
    </section>

    <div class="grid-2">
      <section
        v-for="entry in [
          {
            label: 'Primary Node',
            url: session.state.activeNodeUrl,
            otherUrl: session.state.secondaryNodeUrl,
            state: node1State,
            error: node1Error
          },
          {
            label: 'Secondary Node',
            url: session.state.secondaryNodeUrl,
            otherUrl: session.state.activeNodeUrl,
            state: node2State,
            error: node2Error
          }
        ]"
        :key="entry.label"
        class="panel stack"
      >
        <div class="row" style="justify-content: space-between">
          <div>
            <h2 style="margin: 0">{{ entry.label }}</h2>
            <div class="muted mono" style="font-size: 0.78rem">{{ entry.url }}</div>
          </div>
          <div class="row">
            <span v-if="entry.state" class="badge ok">
              {{ entry.state.node_name }} · v{{ entry.state.scope_version }}
            </span>
            <span v-else class="badge err">offline</span>
            <button
              v-if="confirmShutdownUrl !== entry.url"
              type="button"
              class="danger"
              @click="confirmShutdownUrl = entry.url"
            >
              Snapshot & Shutdown
            </button>
          </div>
        </div>

        <div v-if="confirmShutdownUrl === entry.url" class="notice error row" style="justify-content: space-between">
          <span>Confirm shutdown for {{ entry.url }}?</span>
          <div class="row">
            <button type="button" class="danger" @click="handleShutdown(entry.url)">Confirm</button>
            <button type="button" @click="confirmShutdownUrl = null">Cancel</button>
          </div>
        </div>

        <div v-if="entry.error" class="notice error">{{ entry.error }}</div>

        <template v-if="entry.state">
          <div class="row">
            <span class="badge" :class="entry.state.ingress_paused ? 'warn' : 'ok'">
              Ingress: {{ entry.state.ingress_paused ? 'paused' : 'active' }}
            </span>
            <span class="badge">Threads: {{ entry.state.threads.length }}</span>
            <span class="badge">Exceptions: {{ entry.state.recent_exceptions.length }}</span>
          </div>

          <div v-for="thread in entry.state.threads" :key="thread.index" class="thread-lane stack">
            <div class="row" style="justify-content: space-between">
              <strong>Thread {{ thread.index }}</strong>
              <div class="row">
                <span class="badge mono">queue: {{ thread.queue_depth }}</span>
                <span class="badge mono">proxies: {{ thread.active_proxies }}</span>
              </div>
            </div>

            <div v-if="thread.games.length === 0" class="muted">No games on this thread.</div>
            <div v-else class="table-wrap">
              <table>
                <thead>
                  <tr>
                    <th>Game ID</th>
                    <th>Step</th>
                    <th>Conns</th>
                    <th>Actions</th>
                  </tr>
                </thead>
                <tbody>
                  <tr v-for="game in thread.games" :key="game.game_id">
                    <td class="mono">{{ game.game_id }}</td>
                    <td class="mono">{{ game.current_step }}</td>
                    <td class="mono">{{ game.connections_count }}</td>
                    <td>
                      <div class="row">
                        <button type="button" @click="handleMigrateThread(entry.url, game.game_id)">
                          Move Thread
                        </button>
                        <button
                          type="button"
                          class="primary"
                          @click="handleMigrateNode(entry.url, entry.otherUrl, game.game_id)"
                        >
                          Migrate Node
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
