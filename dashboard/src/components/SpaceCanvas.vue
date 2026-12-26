<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import type { DecodedEntity } from '../types/api'
import type { ThemeMode } from '../composables/useTheme'

const props = withDefaults(
  defineProps<{
    entities: DecodedEntity[]
    step: number
    status: string
    winner: string | null
    gameOver: boolean
    theme?: ThemeMode
  }>(),
  {
    theme: 'light'
  }
)

const canvasRef = ref<HTMLCanvasElement | null>(null)
const zoom = ref(24)
const panX = ref(0)
const panY = ref(0)
const dragging = ref(false)
const lastPointer = ref({ x: 0, y: 0 })

const statusLabel = computed(() => {
  const s = props.status.toLowerCase()
  if (s === 'idle') return 'Ожидание'
  if (s === 'running') return 'Идёт'
  if (s === 'finished') return 'Завершён'
  if (s === 'replay') return 'Реплей'
  return props.status
})

function autoFit(): void {
  const canvas = canvasRef.value
  if (!canvas) {
    return
  }
  const width = canvas.clientWidth || 640
  const height = canvas.clientHeight || 420
  if (props.entities.length === 0) {
    zoom.value = Math.max(16, Math.min(width, height) / 22)
    panX.value = width / 2 - 10 * zoom.value
    panY.value = height / 2 - 10 * zoom.value
    render()
    return
  }
  let minX = Infinity
  let maxX = -Infinity
  let minY = Infinity
  let maxY = -Infinity
  for (const entity of props.entities) {
    minX = Math.min(minX, entity.x)
    maxX = Math.max(maxX, entity.x)
    minY = Math.min(minY, entity.y)
    maxY = Math.max(maxY, entity.y)
  }
  const spanX = Math.max(10, maxX - minX + 6)
  const spanY = Math.max(10, maxY - minY + 6)
  const scale = Math.max(10, Math.min(48, Math.min(width / spanX, height / spanY)))
  zoom.value = scale
  const centerX = (minX + maxX) / 2
  const centerY = (minY + maxY) / 2
  panX.value = width / 2 - centerX * scale
  panY.value = height / 2 - centerY * scale
  render()
}

function colorForOwner(ownerId: string, objectType: string, isDark: boolean): string {
  const lower = objectType.toLowerCase()
  if (lower.includes('torpedo') || lower.includes('rocket')) {
    return isDark ? '#fbbf24' : '#b45309'
  }
  if (ownerId.includes('1')) {
    return isDark ? '#58a6ff' : '#0b6ea8'
  }
  if (ownerId.includes('2')) {
    return isDark ? '#f87171' : '#be123c'
  }
  return isDark ? '#a3e635' : '#4d7c0f'
}

function render(): void {
  const canvas = canvasRef.value
  if (!canvas) {
    return
  }
  const rect = canvas.getBoundingClientRect()
  const width = Math.max(1, Math.floor(rect.width))
  const height = Math.max(1, Math.floor(rect.height))
  const dpr = window.devicePixelRatio || 1
  if (canvas.width !== width * dpr || canvas.height !== height * dpr) {
    canvas.width = width * dpr
    canvas.height = height * dpr
  }
  const ctx = canvas.getContext('2d')
  if (!ctx) {
    return
  }

  const isDark = props.theme === 'dark'
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0)
  ctx.fillStyle = isDark ? '#0e1116' : '#f8fafc'
  ctx.fillRect(0, 0, width, height)

  const scale = zoom.value
  ctx.strokeStyle = isDark ? 'rgba(255, 255, 255, 0.06)' : 'rgba(15, 23, 42, 0.07)'
  ctx.lineWidth = 1
  for (let i = 0; i <= 20; i++) {
    const gx = panX.value + i * scale
    const gy = panY.value + i * scale
    ctx.beginPath()
    ctx.moveTo(gx, panY.value)
    ctx.lineTo(gx, panY.value + 20 * scale)
    ctx.stroke()

    ctx.beginPath()
    ctx.moveTo(panX.value, gy)
    ctx.lineTo(panX.value + 20 * scale, gy)
    ctx.stroke()
  }

  ctx.strokeStyle = isDark ? 'rgba(255, 255, 255, 0.18)' : 'rgba(15, 23, 42, 0.22)'
  ctx.lineWidth = 1.25
  ctx.strokeRect(panX.value, panY.value, 20 * scale, 20 * scale)

  for (const entity of props.entities) {
    const sx = panX.value + entity.x * scale
    const sy = panY.value + entity.y * scale
    const angleRad = (entity.angleNumerator / entity.angleDenominator) * Math.PI * 2
    const color = entity.isAlive
      ? colorForOwner(entity.ownerId, entity.objectType, isDark)
      : isDark
        ? '#52525b'
        : '#94a3b8'

    ctx.save()
    ctx.translate(sx, sy)
    ctx.rotate(angleRad)
    ctx.fillStyle = color
    ctx.strokeStyle = isDark ? 'rgba(255, 255, 255, 0.72)' : '#0f172a'
    ctx.lineWidth = 1.1
    ctx.beginPath()
    ctx.moveTo(13, 0)
    ctx.lineTo(-9, -7.5)
    ctx.lineTo(-5.5, 0)
    ctx.lineTo(-9, 7.5)
    ctx.closePath()
    ctx.fill()
    ctx.stroke()
    ctx.restore()

    ctx.fillStyle = isDark ? '#e5e7eb' : '#111827'
    ctx.font = '12px ui-monospace, SFMono-Regular, Menlo, monospace'
    ctx.fillText(`#${entity.id} ${entity.objectType}`, sx + 13, sy - 9)

    const hudParts: string[] = []
    if (entity.fuel !== null) {
      hudParts.push(`Т:${entity.fuel}`)
    }
    if (entity.ammo !== null) {
      hudParts.push(`Б:${entity.ammo}`)
    }
    if (hudParts.length > 0) {
      ctx.fillStyle = isDark ? '#9ca3af' : '#4b5563'
      ctx.font = '11px ui-monospace, SFMono-Regular, Menlo, monospace'
      ctx.fillText(hudParts.join(' '), sx + 13, sy + 6)
    }
  }
}

function onWheel(event: WheelEvent): void {
  event.preventDefault()
  const factor = event.deltaY < 0 ? 1.12 : 0.88
  zoom.value = Math.max(8, Math.min(80, zoom.value * factor))
  render()
}

function onPointerDown(event: PointerEvent): void {
  dragging.value = true
  lastPointer.value = { x: event.clientX, y: event.clientY }
}

function onPointerMove(event: PointerEvent): void {
  if (!dragging.value) {
    return
  }
  panX.value += event.clientX - lastPointer.value.x
  panY.value += event.clientY - lastPointer.value.y
  lastPointer.value = { x: event.clientX, y: event.clientY }
  render()
}

function onPointerUp(): void {
  dragging.value = false
}

watch(
  () => [props.entities, props.step, props.status, props.winner, props.theme],
  () => render(),
  { deep: true }
)

onMounted(() => {
  autoFit()
  window.addEventListener('resize', render)
})

onBeforeUnmount(() => {
  window.removeEventListener('resize', render)
})
</script>

<template>
  <div class="stack">
    <div class="row-between">
      <div class="row">
        <span class="badge mono">Шаг: {{ step }}</span>
        <span class="badge">{{ statusLabel }}</span>
        <span v-if="winner" class="badge ok">Победитель: {{ winner }}</span>
      </div>
      <div class="row">
        <button type="button" class="sm" @click="autoFit">По размеру</button>
        <button type="button" class="sm" @click="zoom = Math.min(80, zoom * 1.2); render()">+</button>
        <button type="button" class="sm" @click="zoom = Math.max(8, zoom * 0.8); render()">−</button>
      </div>
    </div>

    <div class="canvas-shell">
      <canvas
        ref="canvasRef"
        aria-label="Игровое поле SpaceBattle 2D"
        @wheel="onWheel"
        @pointerdown="onPointerDown"
        @pointermove="onPointerMove"
        @pointerup="onPointerUp"
        @pointerleave="onPointerUp"
      />
      <div v-if="gameOver" class="canvas-overlay">
        <div class="badge ok" style="font-size: 14px">МАТЧ ЗАВЕРШЁН</div>
        <div>Победитель: <strong>{{ winner ?? 'Ничья' }}</strong></div>
      </div>
    </div>
  </div>
</template>
