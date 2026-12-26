<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { getClusterState, getMetrics } from '../api/client'
import { useSession } from '../composables/useSession'
import type { ClusterStateDto, PrometheusMetrics } from '../types/api'

interface Sample {
  ts: number
  msgRate: number
  queueDepth: number
  errors: number
}

const session = useSession()
const metrics = ref<PrometheusMetrics | null>(null)
const cluster = ref<ClusterStateDto | null>(null)
const error = ref<string | null>(null)
const history = ref<Sample[]>([])
const prevMessages = ref<number | null>(null)
const prevTimestamp = ref<number | null>(null)
let timer: number | undefined

const currentMsgRate = computed(() =>
  history.value.length > 0 ? history.value[history.value.length - 1].msgRate : 0
)

function buildPolyline(values: number[], width = 360, height = 120): string {
  if (values.length === 0) {
    return ''
  }
  const max = Math.max(1, ...values)
  const stepX = values.length > 1 ? width / (values.length - 1) : width
  return values
    .map((v, i) => {
      const x = i * stepX
      const y = height - (v / max) * (height - 16) - 8
      return `${x.toFixed(1)},${y.toFixed(1)}`
    })
    .join(' ')
}

const msgRatePoints = computed(() => buildPolyline(history.value.map((s) => s.msgRate)))
const queueDepthPoints = computed(() => buildPolyline(history.value.map((s) => s.queueDepth)))
const errorPoints = computed(() => buildPolyline(history.value.map((s) => s.errors)))

async function poll(): Promise<void> {
  try {
    const [m, c] = await Promise.all([
      getMetrics(session.state.activeNodeUrl),
      getClusterState(session.state.activeNodeUrl, session.state.token)
    ])
    const now = Date.now()
    let rate = 0
    if (prevMessages.value !== null && prevTimestamp.value !== null && now > prevTimestamp.value) {
      const dt = (now - prevTimestamp.value) / 1000
      rate = Math.max(0, (m.spacebattle_messages_total - prevMessages.value) / dt)
    }
    prevMessages.value = m.spacebattle_messages_total
    prevTimestamp.value = now
    metrics.value = m
    cluster.value = c
    error.value = null
    history.value = [
      ...history.value,
      {
        ts: now,
        msgRate: Number(rate.toFixed(2)),
        queueDepth: m.spacebattle_queue_depth,
        errors: m.spacebattle_errors_total
      }
    ].slice(-60)
  } catch (err) {
    error.value = err instanceof Error ? err.message : 'Не удалось получить метрики'
  }
}

onMounted(() => {
  poll()
  timer = window.setInterval(poll, 1000)
})

onBeforeUnmount(() => {
  if (timer !== undefined) {
    window.clearInterval(timer)
  }
})
</script>

<template>
  <div class="stack">
    <div v-if="error" class="notice error">{{ error }}</div>

    <div class="kpi-strip">
      <div class="kpi-cell">
        <div class="kpi-label">Сообщений в секунду</div>
        <div class="kpi-value">{{ currentMsgRate.toFixed(1) }}</div>
      </div>
      <div class="kpi-cell">
        <div class="kpi-label">Всего сообщений</div>
        <div class="kpi-value">{{ metrics?.spacebattle_messages_total ?? 0 }}</div>
      </div>
      <div class="kpi-cell">
        <div class="kpi-label">Активных матчей</div>
        <div class="kpi-value">{{ metrics?.spacebattle_active_games ?? 0 }}</div>
      </div>
      <div class="kpi-cell">
        <div class="kpi-label">Глубина очереди</div>
        <div class="kpi-value">{{ metrics?.spacebattle_queue_depth ?? 0 }}</div>
      </div>
      <div class="kpi-cell">
        <div class="kpi-label">Зрители</div>
        <div class="kpi-value">{{ metrics?.spacebattle_spectators_total ?? 0 }}</div>
      </div>
      <div class="kpi-cell">
        <div class="kpi-label">Ошибки</div>
        <div class="kpi-value">{{ metrics?.spacebattle_errors_total ?? 0 }}</div>
      </div>
      <div class="kpi-cell">
        <div class="kpi-label">Миграции</div>
        <div class="kpi-value">{{ metrics?.spacebattle_migrations_total ?? 0 }}</div>
      </div>
      <div class="kpi-cell">
        <div class="kpi-label">Горячие обновления</div>
        <div class="kpi-value">{{ metrics?.spacebattle_hot_reloads_total ?? 0 }}</div>
      </div>
    </div>

    <div class="grid-2">
      <section class="chart-card">
        <h3>Сообщений в секунду (60 с)</h3>
        <svg class="chart-svg" viewBox="0 0 360 120" preserveAspectRatio="none">
          <polyline fill="none" stroke="var(--accent)" stroke-width="2" :points="msgRatePoints" />
        </svg>
      </section>
      <section class="chart-card">
        <h3>Глубина очереди (60 с)</h3>
        <svg class="chart-svg" viewBox="0 0 360 120" preserveAspectRatio="none">
          <polyline fill="none" stroke="var(--warn)" stroke-width="2" :points="queueDepthPoints" />
        </svg>
      </section>
      <section class="chart-card">
        <h3>Всего ошибок (60 с)</h3>
        <svg class="chart-svg" viewBox="0 0 360 120" preserveAspectRatio="none">
          <polyline fill="none" stroke="var(--err)" stroke-width="2" :points="errorPoints" />
        </svg>
      </section>
    </div>

    <section class="panel stack">
      <h2>Последние исключения ({{ cluster?.recent_exceptions.length ?? 0 }})</h2>
      <div v-if="!cluster || cluster.recent_exceptions.length === 0" class="muted" style="font-size: 13px">
        На узле {{ session.state.activeNodeUrl }} исключения не зафиксированы.
      </div>
      <div v-else class="event-log">
        <div v-for="(item, idx) in cluster.recent_exceptions" :key="idx">
          {{ JSON.stringify(item) }}
        </div>
      </div>
    </section>
  </div>
</template>
