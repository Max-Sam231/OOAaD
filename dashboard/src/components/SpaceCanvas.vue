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
    selectedEntityId?: number | string | null
    theme?: ThemeMode
  }>(),
  {
    selectedEntityId: null,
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
  const spanX = Math.max(10, maxX - minX + 10)
  const spanY = Math.max(10, maxY - minY + 10)
  const scale = Math.max(10, Math.min(48, Math.min(width / spanX, height / spanY)))
  zoom.value = scale
  const centerX = (minX + maxX) / 2
  const centerY = (minY + maxY) / 2
  panX.value = width / 2 - centerX * scale
  panY.value = height / 2 - centerY * scale
  render()
}

function translateObjectType(objectType: string): string {
  const lower = objectType.toLowerCase()
  if (lower === 'ship') return 'Корабль'
  if (lower === 'torpedo') return 'Торпеда'
  return objectType
}

function isProjectile(objectType: string): boolean {
  const lower = objectType.toLowerCase()
  return lower.includes('torpedo') || lower.includes('торпеда')
}

function colorForOwner(ownerId: string, objectType: string, isDark: boolean): string {
  const lower = objectType.toLowerCase()
  if (lower.includes('torpedo') || lower.includes('торпеда') || lower.includes('rocket')) {
    return isDark ? '#fbbf24' : '#d97706'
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
  const worldMinX = Math.floor(-panX.value / scale) - 1
  const worldMaxX = Math.ceil((width - panX.value) / scale) + 1
  const worldMinY = Math.floor(-panY.value / scale) - 1
  const worldMaxY = Math.ceil((height - panY.value) / scale) + 1

  ctx.strokeStyle = isDark ? 'rgba(255, 255, 255, 0.06)' : 'rgba(15, 23, 42, 0.07)'
  ctx.lineWidth = 1
  for (let gxWorld = worldMinX; gxWorld <= worldMaxX; gxWorld++) {
    const gx = panX.value + gxWorld * scale
    ctx.beginPath()
    ctx.moveTo(gx, 0)
    ctx.lineTo(gx, height)
    ctx.stroke()
  }
  for (let gyWorld = worldMinY; gyWorld <= worldMaxY; gyWorld++) {
    const gy = panY.value + gyWorld * scale
    ctx.beginPath()
    ctx.moveTo(0, gy)
    ctx.lineTo(width, gy)
    ctx.stroke()
  }

  ctx.strokeStyle = isDark ? 'rgba(255, 255, 255, 0.18)' : 'rgba(15, 23, 42, 0.22)'
  ctx.lineWidth = 1.25
  const sectorStartX = Math.floor(worldMinX / 20) * 20
  const sectorStartY = Math.floor(worldMinY / 20) * 20
  for (let sxWorld = sectorStartX; sxWorld <= worldMaxX; sxWorld += 20) {
    const gx = panX.value + sxWorld * scale
    ctx.beginPath()
    ctx.moveTo(gx, 0)
    ctx.lineTo(gx, height)
    ctx.stroke()
  }
  for (let syWorld = sectorStartY; syWorld <= worldMaxY; syWorld += 20) {
    const gy = panY.value + syWorld * scale
    ctx.beginPath()
    ctx.moveTo(0, gy)
    ctx.lineTo(width, gy)
    ctx.stroke()
  }

  const tickStep = scale < 16 ? 10 : 5
  ctx.fillStyle = isDark ? 'rgba(229, 231, 235, 0.45)' : 'rgba(15, 23, 42, 0.45)'
  ctx.font = '10px ui-monospace, SFMono-Regular, Menlo, monospace'
  const axisY = Math.min(Math.max(panY.value + 12, 12), height - 6)
  for (let tx = Math.ceil(worldMinX / tickStep) * tickStep; tx <= worldMaxX; tx += tickStep) {
    const gx = panX.value + tx * scale
    if (gx >= 6 && gx <= width - 20) {
      ctx.fillText(`${tx}`, gx + 3, axisY)
    }
  }
  const axisX = Math.min(Math.max(panX.value + 4, 4), width - 24)
  for (let ty = Math.ceil(worldMinY / tickStep) * tickStep; ty <= worldMaxY; ty += tickStep) {
    if (ty === 0) continue
    const gy = panY.value + ty * scale
    if (gy >= 12 && gy <= height - 6) {
      ctx.fillText(`${ty}`, axisX, gy - 3)
    }
  }

  for (const entity of props.entities) {
    const sx = panX.value + entity.x * scale
    const sy = panY.value + entity.y * scale
    const angleRad = (entity.angleNumerator / entity.angleDenominator) * Math.PI * 2
    const color = entity.isAlive
      ? colorForOwner(entity.ownerId, entity.objectType, isDark)
      : isDark
        ? '#52525b'
        : '#94a3b8'
    const isSelected =
      props.selectedEntityId !== null &&
      props.selectedEntityId !== undefined &&
      String(props.selectedEntityId) === String(entity.id)

    if (isSelected) {
      ctx.save()
      ctx.strokeStyle = isDark ? '#38bdf8' : '#0284c7'
      ctx.lineWidth = 2
      ctx.beginPath()
      ctx.arc(sx, sy, 18, 0, Math.PI * 2)
      ctx.stroke()
      ctx.restore()
    }

    ctx.save()
    ctx.translate(sx, sy)
    ctx.rotate(angleRad)
    ctx.fillStyle = color
    ctx.strokeStyle = isDark ? 'rgba(255, 255, 255, 0.72)' : '#0f172a'
    ctx.lineWidth = 1.1
    ctx.beginPath()
    if (isProjectile(entity.objectType)) {
      ctx.moveTo(8, 0)
      ctx.lineTo(0, -5)
      ctx.lineTo(-8, 0)
      ctx.lineTo(0, 5)
    } else {
      ctx.moveTo(13, 0)
      ctx.lineTo(-9, -7.5)
      ctx.lineTo(-5.5, 0)
      ctx.lineTo(-9, 7.5)
    }
    ctx.closePath()
    ctx.fill()
    ctx.stroke()
    ctx.restore()

    const displayType = translateObjectType(entity.objectType)
    ctx.fillStyle = isDark ? '#e5e7eb' : '#111827'
    ctx.font = '12px ui-monospace, SFMono-Regular, Menlo, monospace'
    ctx.fillText(`#${entity.id} ${displayType}`, sx + 13, sy - 9)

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
  () => props.entities.length,
  (nextLen, prevLen) => {
    if (prevLen === 0 && nextLen > 0) {
      autoFit()
    }
  }
)

watch(
  () => [props.entities, props.step, props.status, props.winner, props.theme, props.selectedEntityId],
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
