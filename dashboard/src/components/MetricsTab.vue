<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { getClusterState, getMetrics } from '../api/client'
import { useSession } from '../composables/useSession'
import type { ClusterStateDto, PrometheusMetrics } from '../types/api'

const props = withDefaults(
  defineProps<{
    active?: boolean
  }>(),
  {
    active: true
  }
)

interface Sample {
  ts: number
  msgRate: number
  queueDepth: number
  errors: number
}

interface ChartPoint {
  x: number
  y: number
}

interface ChartSeries {
  id: string
  title: string
  color: string
  latest: string
  max: number
  polyline: string
  points: ChartPoint[]
}

const CHART_W = 360
const CHART_H = 112
const PAD_Y = 12
const PAD_X = 6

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

function buildPoints(values: number[]): { max: number; points: ChartPoint[]; polyline: string } {
  if (values.length === 0) {
    return { max: 1, points: [], polyline: '' }
  }
  const max = Math.max(1, ...values)
  const innerW = CHART_W - PAD_X * 2
  const innerH = CHART_H - PAD_Y * 2
  const points = values.map((v, i) => {
    const x = values.length > 1 ? PAD_X + (i / (values.length - 1)) * innerW : CHART_W / 2
    const y = PAD_Y + innerH - (v / max) * innerH
    return { x: Number(x.toFixed(1)), y: Number(y.toFixed(1)) }
  })
  return {
    max,
    points,
    polyline: points.map((p) => `${p.x},${p.y}`).join(' ')
  }
}

const charts = computed<ChartSeries[]>(() => {
  const msg = buildPoints(history.value.map((s) => s.msgRate))
  const queue = buildPoints(history.value.map((s) => s.queueDepth))
  const errs = buildPoints(history.value.map((s) => s.errors))
  return [
    {
      id: 'msg-rate',
      title: 'Сообщений в секунду',
      color: 'var(--accent)',
      latest: currentMsgRate.value.toFixed(1),
      max: Number(msg.max.toFixed(1)),
      polyline: msg.polyline,
      points: msg.points
    },
    {
      id: 'queue-depth',
      title: 'Глубина очереди',
      color: 'var(--warn)',
      latest: String(metrics.value?.spacebattle_queue_depth ?? 0),
      max: queue.max,
      polyline: queue.polyline,
      points: queue.points
    },
    {
      id: 'errors-total',
      title: 'Всего ошибок',
      color: 'var(--err)',
      latest: String(metrics.value?.spacebattle_errors_total ?? 0),
      max: errs.max,
      polyline: errs.polyline,
      points: errs.points
    }
  ]
})

function formatException(item: string | Record<string, unknown>): string {
  return typeof item === 'string' ? item : JSON.stringify(item)
}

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

function startPolling(): void {
  stopPolling()
  void poll()
  timer = window.setInterval(() => {
    void poll()
  }, 1000)
}

function stopPolling(): void {
  if (timer !== undefined) {
    window.clearInterval(timer)
    timer = undefined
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
  () => session.state.activeNodeUrl,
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
    <div v-if="error" class="notice error">{{ error }}</div>

    <div class="kpi-strip">
      <div class="kpi-cell">
        <div class="kpi-label">Сообщений/с</div>
        <div class="kpi-value">{{ currentMsgRate.toFixed(1) }}</div>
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
        <div class="kpi-label">Ошибки</div>
        <div class="kpi-value">{{ metrics?.spacebattle_errors_total ?? 0 }}</div>
      </div>
    </div>

    <div class="kpi-secondary">
      <span>Всего сообщений <strong class="mono">{{ metrics?.spacebattle_messages_total ?? 0 }}</strong></span>
      <span>Зрители <strong class="mono">{{ metrics?.spacebattle_spectators_total ?? 0 }}</strong></span>
      <span>Миграции <strong class="mono">{{ metrics?.spacebattle_migrations_total ?? 0 }}</strong></span>
      <span>Перезагрузки плагинов <strong class="mono">{{ metrics?.spacebattle_hot_reloads_total ?? 0 }}</strong></span>
    </div>

    <div class="grid-3">
      <section v-for="chart in charts" :key="chart.id" class="chart-card">
        <div class="row-between">
          <h3>{{ chart.title }}</h3>
          <span class="mono" style="font-size: 13px; font-weight: 600" :style="{ color: chart.color }">
            {{ chart.latest }}
          </span>
        </div>
        <svg class="chart-svg" :viewBox="`0 0 ${CHART_W} ${CHART_H}`" preserveAspectRatio="none">
          <line
            :x1="PAD_X"
            :y1="PAD_Y"
            :x2="CHART_W - PAD_X"
            :y2="PAD_Y"
            stroke="var(--hairline-strong)"
            stroke-width="1"
            stroke-dasharray="2 3"
          />
          <line
            :x1="PAD_X"
            :y1="CHART_H - PAD_Y"
            :x2="CHART_W - PAD_X"
            :y2="CHART_H - PAD_Y"
            stroke="var(--hairline-strong)"
            stroke-width="1"
          />
          <polyline
            v-if="chart.points.length > 1"
            fill="none"
            :stroke="chart.color"
            stroke-width="2"
            :points="chart.polyline"
          />
          <rect
            v-for="(pt, idx) in chart.points"
            :key="idx"
            :x="pt.x - 2"
            :y="pt.y - 2"
            width="4"
            height="4"
            :fill="chart.color"
          />
        </svg>
        <div class="row-between muted mono" style="font-size: 11px; margin-top: 4px">
          <span>мин 0</span>
          <span>макс {{ chart.max }}</span>
        </div>
      </section>
    </div>

    <section class="panel stack">
      <h2>Последние исключения ({{ cluster?.recent_exceptions.length ?? 0 }})</h2>
      <div v-if="!cluster || cluster.recent_exceptions.length === 0" class="muted" style="font-size: 13px">
        На узле {{ session.state.activeNodeUrl }} исключений нет.
      </div>
      <div v-else class="event-log">
        <div v-for="(item, idx) in cluster.recent_exceptions" :key="idx">
          {{ formatException(item) }}
        </div>
      </div>
    </section>
  </div>
</template>
