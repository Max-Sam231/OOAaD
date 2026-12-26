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

interface AnimEntity {
  entity: DecodedEntity
  startX: number
  startY: number
  startAngle: number
  targetX: number
  targetY: number
  targetAngle: number
  startTime: number
  x: number
  y: number
  angle: number
  maxFuel: number
}

interface EffectItem {
  kind: 'explosion' | 'muzzle'
  x: number
  y: number
  color: string
  startTime: number
  duration: number
}

const TRANSITION_MS = 220
const MAX_TRAIL_POINTS = 12

const canvasRef = ref<HTMLCanvasElement | null>(null)
const zoom = ref(24)
const panX = ref(0)
const panY = ref(0)
const dragging = ref(false)
const lastPointer = ref({ x: 0, y: 0 })

const animEntities = new Map<string, AnimEntity>()
const trails = new Map<string, Array<{ x: number; y: number }>>()
const effects: EffectItem[] = []
let prevSnapshotMap = new Map<string, DecodedEntity>()
let prevStep = 0
let rafId: number | null = null
let reducedMotion = false

const statusLabel = computed(() => {
  const s = props.status.toLowerCase()
  if (s === 'idle') return 'Ожидание'
  if (s === 'running') return 'Идёт'
  if (s === 'finished') return 'Завершён'
  if (s === 'replay') return 'Реплей'
  return props.status
})

function easeOutCubic(t: number): number {
  return 1 - Math.pow(1 - t, 3)
}

function normalizeAngleDiff(from: number, to: number): number {
  let diff = (to - from) % (Math.PI * 2)
  if (diff > Math.PI) diff -= Math.PI * 2
  if (diff < -Math.PI) diff += Math.PI * 2
  return diff
}

function angleOf(entity: DecodedEntity): number {
  return (entity.angleNumerator / entity.angleDenominator) * Math.PI * 2
}

function translateObjectType(objectType: string): string {
  const lower = objectType.toLowerCase()
  if (lower === 'ship') return 'Корабль'
  if (lower === 'torpedo') return 'Торпеда'
  return objectType
}

function isProjectile(objectType: string): boolean {
  const lower = objectType.toLowerCase()
  return lower.includes('torpedo') || lower.includes('торпеда') || lower.includes('rocket')
}

function colorForOwner(ownerId: string, objectType: string, isDark: boolean): string {
  if (isProjectile(objectType)) {
    return isDark ? '#fbbf24' : '#d97706'
  }
  if (ownerId.includes('1') || ownerId.toLowerCase().includes('alpha')) {
    return isDark ? '#58a6ff' : '#0b6ea8'
  }
  if (ownerId.includes('2') || ownerId.toLowerCase().includes('nova')) {
    return isDark ? '#f87171' : '#be123c'
  }
  return isDark ? '#a3e635' : '#4d7c0f'
}

function syncEntities(nextEntities: DecodedEntity[], nextStep: number): void {
  const now = performance.now()
  const isDark = props.theme === 'dark'

  if (nextStep === 0 || nextStep < prevStep) {
    trails.clear()
    effects.length = 0
  }

  const nextMap = new Map<string, DecodedEntity>()
  for (const entity of nextEntities) {
    nextMap.set(entity.id, entity)
  }

  if (prevStep >= 0 && nextStep > 0) {
    for (const [id, oldEntity] of prevSnapshotMap.entries()) {
      const updated = nextMap.get(id)
      const died =
        !isProjectile(oldEntity.objectType) &&
        oldEntity.isAlive &&
        (!updated || !updated.isAlive)
      if (died) {
        effects.push({
          kind: 'explosion',
          x: oldEntity.x,
          y: oldEntity.y,
          color: colorForOwner(oldEntity.ownerId, oldEntity.objectType, isDark),
          startTime: now,
          duration: 520
        })
      }
    }

    for (const entity of nextEntities) {
      if (isProjectile(entity.objectType) && !prevSnapshotMap.has(entity.id)) {
        effects.push({
          kind: 'muzzle',
          x: entity.x,
          y: entity.y,
          color: isDark ? '#fde047' : '#d97706',
          startTime: now,
          duration: 240
        })
      }
    }
  }

  const activeIds = new Set<string>()
  for (const entity of nextEntities) {
    activeIds.add(entity.id)
    const targetAngle = angleOf(entity)
    const existing = animEntities.get(entity.id)
    const dist = existing
      ? Math.hypot(entity.x - existing.x, entity.y - existing.y)
      : Infinity
    const snap = !existing || reducedMotion || dist > 10 || nextStep === 0

    if (snap) {
      animEntities.set(entity.id, {
        entity,
        startX: entity.x,
        startY: entity.y,
        startAngle: targetAngle,
        targetX: entity.x,
        targetY: entity.y,
        targetAngle,
        startTime: now,
        x: entity.x,
        y: entity.y,
        angle: targetAngle,
        maxFuel: Math.max(existing?.maxFuel ?? 0, entity.fuel ?? 0, 1)
      })
    } else {
      existing.entity = entity
      existing.startX = existing.x
      existing.startY = existing.y
      existing.startAngle = existing.angle
      existing.targetX = entity.x
      existing.targetY = entity.y
      existing.targetAngle = targetAngle
      existing.startTime = now
      existing.maxFuel = Math.max(existing.maxFuel, entity.fuel ?? 0, 1)
    }

    const trail = trails.get(entity.id) ?? []
    const last = trail[trail.length - 1]
    if (!last || Math.hypot(entity.x - last.x, entity.y - last.y) > 0.05) {
      trail.push({ x: entity.x, y: entity.y })
      if (trail.length > MAX_TRAIL_POINTS) {
        trail.shift()
      }
      trails.set(entity.id, trail)
    }
  }

  for (const id of Array.from(animEntities.keys())) {
    if (!activeIds.has(id)) {
      animEntities.delete(id)
      trails.delete(id)
    }
  }

  prevSnapshotMap = nextMap
  prevStep = nextStep
  ensureLoop()
}

function needsAnimationFrame(now: number): boolean {
  for (const item of animEntities.values()) {
    if (now - item.startTime < TRANSITION_MS) {
      return true
    }
  }
  for (const fx of effects) {
    if (now - fx.startTime < fx.duration) {
      return true
    }
  }
  return false
}

function ensureLoop(): void {
  if (rafId !== null) {
    return
  }
  rafId = requestAnimationFrame(tickFrame)
}

function tickFrame(now: number): void {
  rafId = null

  for (const item of animEntities.values()) {
    const rawT = Math.min(1, (now - item.startTime) / TRANSITION_MS)
    const t = reducedMotion ? 1 : easeOutCubic(rawT)
    item.x = item.startX + (item.targetX - item.startX) * t
    item.y = item.startY + (item.targetY - item.startY) * t
    item.angle = item.startAngle + normalizeAngleDiff(item.startAngle, item.targetAngle) * t
  }

  for (let i = effects.length - 1; i >= 0; i--) {
    if (now - effects[i].startTime >= effects[i].duration) {
      effects.splice(i, 1)
    }
  }

  render(now)

  if (needsAnimationFrame(now)) {
    rafId = requestAnimationFrame(tickFrame)
  }
}

function autoFit(): void {
  const canvas = canvasRef.value
  if (!canvas) {
    return
  }
  const width = canvas.clientWidth || 640
  const height = canvas.clientHeight || 420
  const ships = props.entities.filter((entity) => !isProjectile(entity.objectType))
  const candidates = ships.length > 0 ? ships : props.entities
  const bounded = candidates.filter(
    (entity) =>
      Number.isFinite(entity.x) &&
      Number.isFinite(entity.y) &&
      Math.abs(entity.x) <= 80 &&
      Math.abs(entity.y) <= 80
  )
  const target = bounded.length > 0 ? bounded : []
  if (target.length === 0) {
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
  for (const entity of target) {
    minX = Math.min(minX, entity.x)
    maxX = Math.max(maxX, entity.x)
    minY = Math.min(minY, entity.y)
    maxY = Math.max(maxY, entity.y)
  }
  const spanX = Math.max(12, maxX - minX + 10)
  const spanY = Math.max(12, maxY - minY + 10)
  const scale = Math.max(10, Math.min(48, Math.min(width / spanX, height / spanY)))
  zoom.value = scale
  const centerX = (minX + maxX) / 2
  const centerY = (minY + maxY) / 2
  panX.value = width / 2 - centerX * scale
  panY.value = height / 2 - centerY * scale
  render()
}

function render(now: number = performance.now()): void {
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

  for (const item of animEntities.values()) {
    const trail = trails.get(item.entity.id)
    if (!trail || trail.length < 2) continue
    const baseColor = colorForOwner(item.entity.ownerId, item.entity.objectType, isDark)
    ctx.save()
    ctx.lineCap = 'round'
    ctx.lineWidth = isProjectile(item.entity.objectType) ? 1.5 : 2
    for (let i = 1; i < trail.length; i++) {
      const alpha = (i / trail.length) * 0.42
      ctx.strokeStyle = baseColor
      ctx.globalAlpha = alpha
      ctx.beginPath()
      ctx.moveTo(panX.value + trail[i - 1].x * scale, panY.value + trail[i - 1].y * scale)
      ctx.lineTo(panX.value + trail[i].x * scale, panY.value + trail[i].y * scale)
      ctx.stroke()
    }
    ctx.restore()
  }

  for (const fx of effects) {
    const t = Math.min(1, (now - fx.startTime) / fx.duration)
    const sx = panX.value + fx.x * scale
    const sy = panY.value + fx.y * scale
    ctx.save()
    if (fx.kind === 'explosion') {
      ctx.strokeStyle = fx.color
      ctx.globalAlpha = 1 - t
      ctx.lineWidth = 2.5 * (1 - t * 0.5)
      ctx.beginPath()
      ctx.arc(sx, sy, 8 + t * 34, 0, Math.PI * 2)
      ctx.stroke()

      for (let i = 0; i < 8; i++) {
        const a = (i / 8) * Math.PI * 2
        const r1 = 6 + t * 24
        const r2 = r1 + 6 * (1 - t)
        ctx.beginPath()
        ctx.moveTo(sx + Math.cos(a) * r1, sy + Math.sin(a) * r1)
        ctx.lineTo(sx + Math.cos(a) * r2, sy + Math.sin(a) * r2)
        ctx.stroke()
      }
    } else {
      ctx.strokeStyle = fx.color
      ctx.globalAlpha = 0.85 * (1 - t)
      ctx.lineWidth = 1.8
      ctx.beginPath()
      ctx.arc(sx, sy, 3 + t * 14, 0, Math.PI * 2)
      ctx.stroke()
    }
    ctx.restore()
  }

  for (const item of animEntities.values()) {
    const entity = item.entity
    const sx = panX.value + item.x * scale
    const sy = panY.value + item.y * scale
    const angleRad = item.angle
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

    if (!isProjectile(entity.objectType) && entity.fuel !== null) {
      const ratio = Math.max(0, Math.min(1, entity.fuel / item.maxFuel))
      const barW = 34
      const barH = 4
      const bx = sx - barW / 2
      const by = sy + 14
      ctx.fillStyle = isDark ? 'rgba(255,255,255,0.16)' : 'rgba(15,23,42,0.14)'
      ctx.fillRect(bx, by, barW, barH)
      ctx.fillStyle = ratio > 0.5 ? '#10b981' : ratio >= 0.2 ? '#f59e0b' : '#ef4444'
      ctx.fillRect(bx, by, barW * ratio, barH)
    }

    if (!isProjectile(entity.objectType) && entity.ammo !== null && entity.ammo > 0) {
      const maxPips = Math.min(entity.ammo, 8)
      const pipSize = 3
      const gap = 2
      const totalW = maxPips * pipSize + (maxPips - 1) * gap
      const pxStart = sx - totalW / 2
      const py = sy + 20
      ctx.fillStyle = isDark ? '#fbbf24' : '#d97706'
      for (let i = 0; i < maxPips; i++) {
        ctx.fillRect(pxStart + i * (pipSize + gap), py, pipSize, pipSize)
      }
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
  () => {
    syncEntities(props.entities, props.step)
  },
  { deep: true }
)

onMounted(() => {
  reducedMotion =
    typeof window !== 'undefined' &&
    typeof window.matchMedia === 'function' &&
    window.matchMedia('(prefers-reduced-motion: reduce)').matches
  syncEntities(props.entities, props.step)
  autoFit()
  window.addEventListener('resize', () => render())
})

onBeforeUnmount(() => {
  if (rafId !== null) {
    cancelAnimationFrame(rafId)
    rafId = null
  }
  window.removeEventListener('resize', () => render())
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
