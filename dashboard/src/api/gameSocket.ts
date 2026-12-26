import type {
  DecodedEntity,
  GameSnapshotDto,
  OutgoingPlayerCommand,
  RawEntityProperties,
  ServerFrame
} from '../types/api'
import { normalizeBaseUrl } from './client'

export type ConnectionState = 'disconnected' | 'connecting' | 'connected' | 'migrating' | 'error'

export function parseServerFrame(rawData: string): ServerFrame | null {
  let parsed: unknown
  try {
    parsed = JSON.parse(rawData)
  } catch {
    return null
  }
  if (!parsed || typeof parsed !== 'object') {
    return null
  }
  const record = parsed as Record<string, unknown>

  if (record.type === 'game_migrated' && typeof record.game_id === 'string' && typeof record.target_url === 'string') {
    return {
      type: 'game_migrated',
      game_id: record.game_id,
      target_url: record.target_url
    }
  }

  if (record.kind === 'state' && typeof record.game_id === 'string') {
    return {
      kind: 'state',
      game_id: record.game_id,
      step: typeof record.step === 'number' ? record.step : 0,
      status: typeof record.status === 'string' ? record.status : 'running',
      winner: typeof record.winner === 'string' ? record.winner : null,
      objects:
        record.objects && typeof record.objects === 'object'
          ? (record.objects as Record<string, RawEntityProperties>)
          : {}
    }
  }

  if (record.kind === 'game_over' && typeof record.game_id === 'string') {
    return {
      kind: 'game_over',
      game_id: record.game_id,
      step: typeof record.step === 'number' ? record.step : 0,
      status: typeof record.status === 'string' ? record.status : 'finished',
      winner: typeof record.winner === 'string' ? record.winner : null,
      alive_ships:
        record.alive_ships && typeof record.alive_ships === 'object'
          ? (record.alive_ships as Record<string, number>)
          : {}
    }
  }

  if (record.kind === 'error') {
    return {
      kind: 'error',
      code: typeof record.code === 'string' ? record.code : 'ERROR',
      game_id: typeof record.game_id === 'string' ? record.game_id : '',
      message: typeof record.message === 'string' ? record.message : 'Неизвестная ошибка'
    }
  }

  return null
}

const CORE_ENTITY_KEYS = new Set([
  'ObjectId',
  'ObjectType',
  'OwnerId',
  'Position',
  'Angle',
  'Speed',
  'Fuel',
  'Ammo',
  'IsAlive'
])

function formatPropertyValue(value: unknown): string {
  if (value === null || value === undefined) {
    return '—'
  }
  if (Array.isArray(value)) {
    return `[${value.join(', ')}]`
  }
  if (typeof value === 'object') {
    return JSON.stringify(value)
  }
  return String(value)
}

export function decodeEntities(objects: Record<string, RawEntityProperties>): DecodedEntity[] {
  return Object.entries(objects).map(([id, props]) => {
    const pos = props.Position?.value
    const angle = props.Angle?.value
    const extraProperties: Record<string, string> = {}
    for (const [key, typed] of Object.entries(props)) {
      if (CORE_ENTITY_KEYS.has(key) || !typed) {
        continue
      }
      extraProperties[key] = formatPropertyValue(typed.value)
    }
    return {
      id,
      objectType: typeof props.ObjectType?.value === 'string' ? props.ObjectType.value : 'Корабль',
      ownerId: typeof props.OwnerId?.value === 'string' ? props.OwnerId.value : '',
      x: Array.isArray(pos) && typeof pos[0] === 'number' ? pos[0] : 0,
      y: Array.isArray(pos) && typeof pos[1] === 'number' ? pos[1] : 0,
      angleNumerator: Array.isArray(angle) && typeof angle[0] === 'number' ? angle[0] : 0,
      angleDenominator:
        Array.isArray(angle) && typeof angle[1] === 'number' && angle[1] !== 0 ? angle[1] : 8,
      speed: typeof props.Speed?.value === 'number' ? props.Speed.value : null,
      fuel: typeof props.Fuel?.value === 'number' ? props.Fuel.value : null,
      ammo: typeof props.Ammo?.value === 'number' ? props.Ammo.value : null,
      isAlive: typeof props.IsAlive?.value === 'boolean' ? props.IsAlive.value : true,
      extraProperties
    }
  })
}

export function decodeSnapshotEntities(snapshot: Pick<GameSnapshotDto, 'items'>): DecodedEntity[] {
  if (!snapshot || !snapshot.items || typeof snapshot.items !== 'object') {
    return []
  }
  return decodeEntities(snapshot.items)
}

export function buildWebSocketUrl(
  baseUrl: string,
  gameId: string,
  mode: 'spectator' | 'player',
  token?: string | null
): string {
  const normalized = normalizeBaseUrl(baseUrl)
  const wsBase = normalized.replace(/^http:\/\//i, 'ws://').replace(/^https:\/\//i, 'wss://')
  const params = new URLSearchParams({ gameId, mode })
  if (token) {
    params.set('token', token)
  }
  return `${wsBase}/ws?${params.toString()}`
}

export interface GameSocketCallbacks {
  onStateChange: (state: ConnectionState, url: string) => void
  onFrame: (frame: ServerFrame) => void
  onMigrated: (targetUrl: string, gameId: string) => void
  onError: (message: string) => void
}

export interface GameSocketOptions {
  baseUrl: string
  gameId: string
  mode: 'spectator' | 'player'
  token?: string | null
}

export class GameSocketClient {
  private socket: WebSocket | null = null
  private currentOptions: GameSocketOptions | null = null
  private intentionalClose = false
  private readonly callbacks: GameSocketCallbacks

  constructor(callbacks: GameSocketCallbacks) {
    this.callbacks = callbacks
  }

  connect(options: GameSocketOptions): void {
    this.disconnect()
    this.intentionalClose = false
    this.currentOptions = options
    this.openSocket(options)
  }

  private openSocket(options: GameSocketOptions): void {
    const url = buildWebSocketUrl(options.baseUrl, options.gameId, options.mode, options.token)
    this.callbacks.onStateChange('connecting', url)

    const ws = new WebSocket(url)
    this.socket = ws

    ws.onopen = () => {
      if (this.socket !== ws) {
        return
      }
      this.callbacks.onStateChange('connected', url)
    }

    ws.onmessage = (event) => {
      if (this.socket !== ws || typeof event.data !== 'string') {
        return
      }
      const frame = parseServerFrame(event.data)
      if (!frame) {
        this.callbacks.onError(`Нераспознанный кадр WebSocket: ${event.data}`)
        return
      }
      this.callbacks.onFrame(frame)
      if ('type' in frame && frame.type === 'game_migrated') {
        this.callbacks.onStateChange('migrating', frame.target_url)
        this.callbacks.onMigrated(frame.target_url, frame.game_id)
        const nextOptions: GameSocketOptions = {
          ...options,
          baseUrl: frame.target_url,
          gameId: frame.game_id
        }
        this.currentOptions = nextOptions
        ws.close()
        this.openSocket(nextOptions)
      }
    }

    ws.onerror = () => {
      if (this.socket !== ws) {
        return
      }
      this.callbacks.onStateChange('error', url)
      this.callbacks.onError('Ошибка соединения WebSocket')
    }

    ws.onclose = () => {
      if (this.socket !== ws) {
        return
      }
      this.socket = null
      if (!this.intentionalClose) {
        this.callbacks.onStateChange('disconnected', url)
      }
    }
  }

  sendCommand(command: OutgoingPlayerCommand): boolean {
    if (!this.socket || this.socket.readyState !== WebSocket.OPEN) {
      return false
    }
    this.socket.send(JSON.stringify(command))
    return true
  }

  getCurrentBaseUrl(): string | null {
    return this.currentOptions?.baseUrl ?? null
  }

  disconnect(): void {
    this.intentionalClose = true
    if (this.socket) {
      const ws = this.socket
      this.socket = null
      ws.close()
    }
    this.callbacks.onStateChange('disconnected', '')
  }
}
