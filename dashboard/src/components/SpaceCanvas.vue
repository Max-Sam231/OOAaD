<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import type { DecodedEntity } from '../types/api'
import type { ThemeMode } from '../composables/useTheme'
import { resolveOwnerName } from '../composables/useSession'

const props = withDefaults(
  defineProps<{
    entities: DecodedEntity[]
    step: number
    status: string
    winner: string | null
    winnerLabel?: string | null
    gameOver: boolean
    selectedEntityId?: number | string | null
    hideStatus?: boolean
    emptyHint?: string
    theme?: ThemeMode
  }>(),
  {
    winnerLabel: null,
    selectedEntityId: null,
    hideStatus: false,
    emptyHint: '',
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

const displayWinner = computed(() => {
  if (!props.winner) return null
  return props.winnerLabel ?? resolveOwnerName(props.winner)
})

const LIGHT_TEAM_COLORS = ['#1a5c96', '#b91c1c', '#157347', '#b45309']
const DARK_TEAM_COLORS = ['#58a6ff', '#f87171', '#4ade80', '#fbbf24']

function buildOwnerColorMap(entities: DecodedEntity[]): Map<string, number> {
  const map = new Map<string, number>()
  let preferredOwner = ''
  if (props.selectedEntityId !== null && props.selectedEntityId !== undefined) {
    const selected = entities.find((e) => String(e.id) === String(props.selectedEntityId))
    if (selected?.ownerId) {
      preferredOwner = selected.ownerId
    }
  }
  const owners = Array.from(
    new Set(
      entities
        .filter((e) => !isProjectile(e.objectType) && e.ownerId)
        .map((e) => e.ownerId)
    )
  ).sort((a, b) => a.localeCompare(b))

  if (preferredOwner) {
    map.set(preferredOwner, 0)
  }
  let slot = map.size
  for (const owner of owners) {
    if (!map.has(owner)) {
      map.set(owner, slot)
      slot += 1
    }
  }
  return map
}

function colorForOwner(
  ownerId: string,
  objectType: string,
  isDark: boolean,
  ownerSlots?: Map<string, number>
): string {
  if (isProjectile(objectType)) {
    return isDark ? '#fbbf24' : '#cf2e22'
  }
  const palette = isDark ? DARK_TEAM_COLORS : LIGHT_TEAM_COLORS
  const slot = ownerSlots?.get(ownerId)
  if (slot !== undefined) {
    return palette[slot % palette.length]
  }
  let hash = 0
  for (let i = 0; i < ownerId.length; i++) {
    hash = (hash * 31 + ownerId.charCodeAt(i)) >>> 0
  }
  return palette[hash % palette.length]
}

function syncEntities(nextEntities: DecodedEntity[], nextStep: number): void {
  const now = performance.now()
  const isDark = props.theme === 'dark'
  const ownerSlots = buildOwnerColorMap(nextEntities)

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
          color: colorForOwner(oldEntity.ownerId, oldEntity.objectType, isDark, ownerSlots),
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
  const spanX = Math.max(12, maxX - minX + 12)
  const spanY = Math.max(12, maxY - minY + 12)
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
  const ownerSlots = buildOwnerColorMap(props.entities)
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0)
  ctx.fillStyle = isDark ? '#131c26' : '#fbfcfa'
  ctx.fillRect(0, 0, width, height)

  const scale = zoom.value
  const rulerTop = 22
  const rulerLeft = 28
  const worldMinX = Math.floor(-panX.value / scale) - 1
  const worldMaxX = Math.ceil((width - panX.value) / scale) + 1
  const worldMinY = Math.floor(-panY.value / scale) - 1
  const worldMaxY = Math.ceil((height - panY.value) / scale) + 1

  // Minor 1x1 topographic grid
  ctx.strokeStyle = isDark ? 'rgba(255, 255, 255, 0.055)' : '#dde3db'
  ctx.lineWidth = 1
  for (let gxWorld = worldMinX; gxWorld <= worldMaxX; gxWorld++) {
    const gx = panX.value + gxWorld * scale
    ctx.beginPath()
    ctx.moveTo(gx, rulerTop)
    ctx.lineTo(gx, height)
    ctx.stroke()
  }
  for (let gyWorld = worldMinY; gyWorld <= worldMaxY; gyWorld++) {
    const gy = panY.value + gyWorld * scale
    ctx.beginPath()
    ctx.moveTo(rulerLeft, gy)
    ctx.lineTo(width, gy)
    ctx.stroke()
  }

  // Dashed midpoint contour reference lines at 10, 30, ...
  ctx.save()
  ctx.strokeStyle = isDark ? 'rgba(255, 255, 255, 0.08)' : '#c7d1c8'
  ctx.lineWidth = 1
  ctx.setLineDash([5, 4])
  const midStartX = Math.floor(worldMinX / 20) * 20 + 10
  const midStartY = Math.floor(worldMinY / 20) * 20 + 10
  for (let mx = midStartX; mx <= worldMaxX; mx += 20) {
    const gx = panX.value + mx * scale
    ctx.beginPath()
    ctx.moveTo(gx, rulerTop)
    ctx.lineTo(gx, height)
    ctx.stroke()
  }
  for (let my = midStartY; my <= worldMaxY; my += 20) {
    const gy = panY.value + my * scale
    ctx.beginPath()
    ctx.moveTo(rulerLeft, gy)
    ctx.lineTo(width, gy)
    ctx.stroke()
  }
  ctx.restore()

  // Sector 20x20 boundaries
  ctx.strokeStyle = isDark ? 'rgba(255, 255, 255, 0.22)' : '#85928a'
  ctx.lineWidth = 1.25
  const sectorStartX = Math.floor(worldMinX / 20) * 20
  const sectorStartY = Math.floor(worldMinY / 20) * 20
  for (let sxWorld = sectorStartX; sxWorld <= worldMaxX; sxWorld += 20) {
    const gx = panX.value + sxWorld * scale
    ctx.beginPath()
    ctx.moveTo(gx, rulerTop)
    ctx.lineTo(gx, height)
    ctx.stroke()
  }
  for (let syWorld = sectorStartY; syWorld <= worldMaxY; syWorld += 20) {
    const gy = panY.value + syWorld * scale
    ctx.beginPath()
    ctx.moveTo(rulerLeft, gy)
    ctx.lineTo(width, gy)
    ctx.stroke()
  }

  // Sector index tags (S0,0, S1,0, ...)
  ctx.fillStyle = isDark ? 'rgba(184, 196, 208, 0.42)' : '#748278'
  ctx.font = '10px "JetBrains Mono", ui-monospace, SFMono-Regular, Menlo, monospace'
  for (let sxWorld = sectorStartX; sxWorld <= worldMaxX; sxWorld += 20) {
    for (let syWorld = sectorStartY; syWorld <= worldMaxY; syWorld += 20) {
      const lx = panX.value + sxWorld * scale + 6
      const ly = panY.value + syWorld * scale + 13
      if (lx >= rulerLeft && lx <= width - 34 && ly >= rulerTop + 8 && ly <= height - 6) {
        ctx.fillText(`S${Math.floor(sxWorld / 20)},${Math.floor(syWorld / 20)}`, lx, ly)
      }
    }
  }

  for (const item of animEntities.values()) {
    const trail = trails.get(item.entity.id)
    if (!trail || trail.length < 2) continue
    const baseColor = colorForOwner(item.entity.ownerId, item.entity.objectType, isDark, ownerSlots)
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
      ? colorForOwner(entity.ownerId, entity.objectType, isDark, ownerSlots)
      : isDark
        ? '#52525b'
        : '#94a3b8'
    const isSelected =
      props.selectedEntityId !== null &&
      props.selectedEntityId !== undefined &&
      String(props.selectedEntityId) === String(entity.id)

    if (isSelected) {
      ctx.save()
      ctx.strokeStyle = isDark ? '#58a6ff' : '#1a5c96'
      ctx.lineWidth = 1.5
      ctx.setLineDash([4, 3])
      ctx.beginPath()
      ctx.arc(sx, sy, 22, 0, Math.PI * 2)
      ctx.stroke()
      ctx.restore()
    }

    // Forward vector heading tick for ships
    if (!isProjectile(entity.objectType) && entity.isAlive) {
      ctx.save()
      ctx.strokeStyle = color
      ctx.lineWidth = 1.4
      ctx.globalAlpha = 0.72
      ctx.beginPath()
      ctx.moveTo(sx + Math.cos(angleRad) * 18, sy + Math.sin(angleRad) * 18)
      ctx.lineTo(sx + Math.cos(angleRad) * 34, sy + Math.sin(angleRad) * 34)
      ctx.stroke()
      ctx.restore()
    }

    ctx.save()
    ctx.translate(sx, sy)
    ctx.rotate(angleRad)
    ctx.fillStyle = color
    ctx.strokeStyle = isDark ? 'rgba(255, 255, 255, 0.78)' : '#18222e'
    ctx.lineWidth = 1.1
    ctx.beginPath()
    if (isProjectile(entity.objectType)) {
      ctx.moveTo(9, 0)
      ctx.lineTo(0, -5)
      ctx.lineTo(-9, 0)
      ctx.lineTo(0, 5)
    } else {
      ctx.moveTo(14, 0)
      ctx.lineTo(-10, -8)
      ctx.lineTo(-6, 0)
      ctx.lineTo(-10, 8)
    }
    ctx.closePath()
    ctx.fill()
    ctx.stroke()
    ctx.restore()

    // Measured label plate above entity (never clips text)
    const displayOwner = entity.ownerId ? resolveOwnerName(entity.ownerId) : translateObjectType(entity.objectType)
    const labelText = isProjectile(entity.objectType)
      ? `#${entity.id} ${translateObjectType(entity.objectType)}`
      : isSelected
        ? `#${entity.id} ${displayOwner} (${entity.x},${entity.y})`
        : `#${entity.id} ${displayOwner}`
    ctx.font = '600 11px "JetBrains Mono", ui-monospace, SFMono-Regular, Menlo, monospace'
    const textW = ctx.measureText(labelText).width
    const plateW = textW + 12
    const plateH = 18
    const plateX = sx - plateW / 2
    const plateY = sy - (isProjectile(entity.objectType) ? 28 : 42)
    ctx.fillStyle = isProjectile(entity.objectType)
      ? isDark
        ? 'rgba(11, 17, 24, 0.85)'
        : 'rgba(251, 252, 250, 0.92)'
      : isSelected
        ? isDark
          ? '#0b1118'
          : '#18222e'
        : isDark
          ? '#26181a'
          : '#fcf4f4'
    ctx.strokeStyle = isProjectile(entity.objectType)
      ? color
      : isSelected
        ? isDark
          ? '#58a6ff'
          : '#18222e'
        : color
    ctx.lineWidth = 1
    ctx.fillRect(plateX, plateY, plateW, plateH)
    ctx.strokeRect(plateX, plateY, plateW, plateH)
    ctx.fillStyle = isProjectile(entity.objectType)
      ? isDark
        ? '#fde68a'
        : '#7f1d1d'
      : isSelected
        ? '#ffffff'
        : isDark
          ? '#fecaca'
          : '#7f1d1d'
    ctx.fillText(labelText, plateX + 6, plateY + 13)

    if (!isProjectile(entity.objectType) && entity.fuel !== null) {
      const ratio = Math.max(0, Math.min(1, entity.fuel / item.maxFuel))
      const barW = 38
      const barH = 4
      const bx = sx - barW / 2
      const by = sy + 26
      ctx.fillStyle = isDark ? 'rgba(255,255,255,0.16)' : '#d5dce2'
      ctx.fillRect(bx, by, barW, barH)
      ctx.fillStyle = ratio > 0.5 ? (isDark ? '#58a6ff' : '#1a5c96') : ratio >= 0.2 ? '#f59e0b' : '#cf2e22'
      ctx.fillRect(bx, by, barW * ratio, barH)
    }

    if (!isProjectile(entity.objectType) && entity.ammo !== null && entity.ammo > 0) {
      const maxPips = Math.min(entity.ammo, 8)
      const pipSize = 3
      const gap = 2
      const totalW = maxPips * pipSize + (maxPips - 1) * gap
      const pxStart = sx - totalW / 2
      const py = sy + 33
      ctx.fillStyle = isDark ? '#fbbf24' : '#cf2e22'
      for (let i = 0; i < maxPips; i++) {
        ctx.fillRect(pxStart + i * (pipSize + gap), py, pipSize, pipSize)
      }
    }
  }

  // Perimeter coordinate ruler strips (drawn on top so pan/zoom never loses coordinates)
  ctx.fillStyle = isDark ? 'rgba(20, 29, 39, 0.94)' : 'rgba(247, 249, 245, 0.94)'
  ctx.fillRect(0, 0, width, rulerTop)
  ctx.fillRect(0, 0, rulerLeft, height)
  ctx.strokeStyle = isDark ? '#243242' : '#dce1da'
  ctx.lineWidth = 1
  ctx.beginPath()
  ctx.moveTo(rulerLeft, rulerTop)
  ctx.lineTo(width, rulerTop)
  ctx.moveTo(rulerLeft, rulerTop)
  ctx.lineTo(rulerLeft, height)
  ctx.stroke()

  const tickStep = scale < 16 ? 10 : 5
  ctx.fillStyle = isDark ? '#8393a3' : '#5c6b77'
  ctx.font = '10px "JetBrains Mono", ui-monospace, SFMono-Regular, Menlo, monospace'
  for (let tx = Math.ceil(worldMinX / tickStep) * tickStep; tx <= worldMaxX; tx += tickStep) {
    const gx = panX.value + tx * scale
    if (gx >= rulerLeft + 4 && gx <= width - 18) {
      ctx.fillText(`${tx}`, gx + 2, 14)
    }
  }
  for (let ty = Math.ceil(worldMinY / tickStep) * tickStep; ty <= worldMaxY; ty += tickStep) {
    const gy = panY.value + ty * scale
    if (gy >= rulerTop + 10 && gy <= height - 6) {
      ctx.fillText(`${ty}`, 4, gy + 3)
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

function handleResize(): void {
  render()
}

onMounted(() => {
  reducedMotion =
    typeof window !== 'undefined' &&
    typeof window.matchMedia === 'function' &&
    window.matchMedia('(prefers-reduced-motion: reduce)').matches
  syncEntities(props.entities, props.step)
  autoFit()
  window.addEventListener('resize', handleResize)
})

onBeforeUnmount(() => {
  if (rafId !== null) {
    cancelAnimationFrame(rafId)
    rafId = null
  }
  window.removeEventListener('resize', handleResize)
})
</script>

<template>
  <div class="arena-sheet">
    <div class="arena-sheet-head">
      <div class="arena-head-left">
        <slot name="header-left" />
        <span class="mono muted">Шаг {{ step }}</span>
        <span v-if="!hideStatus" class="muted">{{ statusLabel }}</span>
        <span v-if="displayWinner" class="badge ok">Победитель: {{ displayWinner }}</span>
      </div>
      <div class="row">
        <button type="button" class="sm" @click="autoFit">По размеру</button>
        <button type="button" class="sm" aria-label="Приблизить" @click="zoom = Math.min(80, zoom * 1.2); render()">+</button>
        <button type="button" class="sm" aria-label="Отдалить" @click="zoom = Math.max(8, zoom * 0.8); render()">−</button>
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
      <div v-if="entities.length === 0 && !gameOver && emptyHint" class="canvas-empty-hint">
        <span>{{ emptyHint }}</span>
      </div>
      <div v-if="gameOver" class="canvas-overlay">
        <div class="overlay-title">Матч завершён</div>
        <div>Победитель: <strong>{{ displayWinner ?? 'Ничья' }}</strong></div>
      </div>
    </div>
  </div>
</template>
