<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref, watch } from 'vue'
import type { DecodedEntity } from '../types/api'

const props = defineProps<{
  entities: DecodedEntity[]
  step: number
  status: string
  winner: string | null
  gameOver: boolean
}>()

const canvasRef = ref<HTMLCanvasElement | null>(null)
const zoom = ref(24)
const panX = ref(0)
const panY = ref(0)
const dragging = ref(false)
const lastPointer = ref({ x: 0, y: 0 })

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

function colorForOwner(ownerId: string, objectType: string): string {
  if (objectType.toLowerCase().includes('torpedo') || objectType.toLowerCase().includes('rocket')) {
    return '#f59e0b'
  }
  if (ownerId.includes('1')) {
    return '#38bdf8'
  }
  if (ownerId.includes('2')) {
    return '#f43f5e'
  }
  return '#a78bfa'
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

  ctx.setTransform(dpr, 0, 0, dpr, 0, 0)
  ctx.fillStyle = '#070b12'
  ctx.fillRect(0, 0, width, height)

  const scale = zoom.value
  ctx.strokeStyle = '#142033'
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

  ctx.strokeStyle = '#2b3e5e'
  ctx.lineWidth = 1.5
  ctx.strokeRect(panX.value, panY.value, 20 * scale, 20 * scale)

  for (const entity of props.entities) {
    const sx = panX.value + entity.x * scale
    const sy = panY.value + entity.y * scale
    const angleRad = (entity.angleNumerator / entity.angleDenominator) * Math.PI * 2
    const color = entity.isAlive ? colorForOwner(entity.ownerId, entity.objectType) : '#475569'

    ctx.save()
    ctx.translate(sx, sy)
    ctx.rotate(angleRad)
    ctx.fillStyle = color
    ctx.strokeStyle = '#e2e8f0'
    ctx.lineWidth = 1.2
    ctx.beginPath()
    ctx.moveTo(14, 0)
    ctx.lineTo(-10, -8)
    ctx.lineTo(-6, 0)
    ctx.lineTo(-10, 8)
    ctx.closePath()
    ctx.fill()
    ctx.stroke()
    ctx.restore()

    ctx.fillStyle = '#e6edf7'
    ctx.font = '12px ui-monospace, SFMono-Regular, Menlo, monospace'
    const label = `#${entity.id} ${entity.objectType}`
    ctx.fillText(label, sx + 14, sy - 10)

    const hudParts: string[] = []
    if (entity.fuel !== null) {
      hudParts.push(`F:${entity.fuel}`)
    }
    if (entity.ammo !== null) {
      hudParts.push(`A:${entity.ammo}`)
    }
    if (hudParts.length > 0) {
      ctx.fillStyle = '#93a4bd'
      ctx.font = '11px ui-monospace, SFMono-Regular, Menlo, monospace'
      ctx.fillText(hudParts.join(' '), sx + 14, sy + 6)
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
  () => [props.entities, props.step, props.status, props.winner],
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
    <div class="row" style="justify-content: space-between">
      <div class="row">
        <span class="badge mono">Step: {{ step }}</span>
        <span class="badge">{{ status }}</span>
        <span v-if="winner" class="badge ok">Winner: {{ winner }}</span>
      </div>
      <div class="row">
        <button type="button" @click="autoFit">Auto-Fit</button>
        <button type="button" @click="zoom = Math.min(80, zoom * 1.2); render()">Zoom +</button>
        <button type="button" @click="zoom = Math.max(8, zoom * 0.8); render()">Zoom -</button>
      </div>
    </div>

    <div class="canvas-shell">
      <canvas
        ref="canvasRef"
        aria-label="SpaceBattle 2D arena canvas"
        @wheel="onWheel"
        @pointerdown="onPointerDown"
        @pointermove="onPointerMove"
        @pointerup="onPointerUp"
        @pointerleave="onPointerUp"
      />
      <div v-if="gameOver" class="canvas-overlay">
        <div class="badge ok" style="font-size: 1rem">GAME OVER</div>
        <div>Winner: <strong>{{ winner ?? 'Draw' }}</strong></div>
      </div>
    </div>
  </div>
</template>
