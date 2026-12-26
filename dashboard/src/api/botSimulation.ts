import { loginUser, registerUser } from './client'
import { decodeEntities, GameSocketClient } from './gameSocket'
import type { AuthResponse, DecodedEntity, DynamicActionSpec, ServerFrame } from '../types/api'

export interface BotParticipantConfig {
  ownerId: string
  token: string
  label: string
}

export interface BotSimulationStartOptions {
  baseUrl: string
  gameId: string
  bots: BotParticipantConfig[]
  availableActions: DynamicActionSpec[]
  intervalMs?: number
  onLog?: (message: string) => void
  onGameOver?: (winner: string | null) => void
}

interface ManagedBot {
  config: BotParticipantConfig
  socket: GameSocketClient
  step: number
  entities: DecodedEntity[]
  connected: boolean
  roundRobin: number
}

export async function ensureBotAccount(
  baseUrl: string,
  username: string,
  password: string
): Promise<AuthResponse> {
  try {
    return await loginUser(baseUrl, username, password)
  } catch {
    return await registerUser(baseUrl, username, password, 'Player')
  }
}

export function pickBotAction(
  entity: DecodedEntity,
  _allEntities: DecodedEntity[],
  availableActions: DynamicActionSpec[],
  rng: () => number = Math.random
): string | null {
  if (availableActions.length === 0) {
    return null
  }
  const hasAction = (cmd: string) => availableActions.some((a) => a.commandType === cmd)
  const nearBounds = entity.x < 2 || entity.x > 18 || entity.y < 2 || entity.y > 18

  if (nearBounds && hasAction('Macro.Rotate')) {
    return 'Macro.Rotate'
  }

  const canShoot = hasAction('Macro.Shoot') && (entity.ammo ?? 1) > 0
  if (canShoot && rng() < 0.25) {
    return 'Macro.Shoot'
  }

  const canMove = hasAction('Macro.Move')
  const canRotate = hasAction('Macro.Rotate')
  if (canMove && canRotate) {
    return rng() < 0.7 ? 'Macro.Move' : 'Macro.Rotate'
  }
  if (canMove) {
    return 'Macro.Move'
  }
  if (canRotate) {
    return 'Macro.Rotate'
  }

  const eligible = availableActions.filter((a) => {
    if (a.commandType === 'Macro.Shoot') {
      return (entity.ammo ?? 1) > 0
    }
    return true
  })
  const pool = eligible.length > 0 ? eligible : availableActions
  const idx = Math.min(pool.length - 1, Math.floor(rng() * pool.length))
  return pool[idx]?.commandType ?? null
}

export class BotSimulationController {
  private managed: ManagedBot[] = []
  private timer: ReturnType<typeof setInterval> | null = null
  private availableActions: DynamicActionSpec[] = []
  private gameId = ''
  private intervalMs = 500
  private paused = false
  private running = false
  private onLog: ((message: string) => void) | undefined
  private onGameOver: ((winner: string | null) => void) | undefined

  isRunning(): boolean {
    return this.running
  }

  isPaused(): boolean {
    return this.paused
  }

  start(options: BotSimulationStartOptions): void {
    this.stop()
    this.gameId = options.gameId
    this.availableActions = options.availableActions
    this.intervalMs = options.intervalMs ?? 500
    this.onLog = options.onLog
    this.onGameOver = options.onGameOver
    this.paused = false
    this.running = true

    this.managed = options.bots.map((config) => {
      const bot: ManagedBot = {
        config,
        socket: null as unknown as GameSocketClient,
        step: 0,
        entities: [],
        connected: false,
        roundRobin: 0
      }

      bot.socket = new GameSocketClient({
        onStateChange(state) {
          bot.connected = state === 'connected'
        },
        onFrame: (frame: ServerFrame) => {
          if ('type' in frame) {
            this.gameId = frame.game_id
            this.onLog?.(`${config.label}: миграция → ${frame.target_url}`)
            return
          }
          if (frame.kind === 'state') {
            bot.step = frame.step
            bot.entities = decodeEntities(frame.objects)
            if (frame.status === 'finished') {
              this.onGameOver?.(frame.winner)
              this.stop()
            }
            return
          }
          if (frame.kind === 'game_over') {
            bot.step = frame.step
            this.onGameOver?.(frame.winner)
            this.stop()
            return
          }
          if (frame.kind === 'error') {
            this.onLog?.(`${config.label}: ${frame.code}: ${frame.message}`)
          }
        },
        onMigrated: () => {},
        onError: (message) => {
          this.onLog?.(`${config.label}: ${message}`)
        }
      })

      bot.socket.connect({
        baseUrl: options.baseUrl,
        gameId: options.gameId,
        mode: 'player',
        token: config.token
      })

      return bot
    })

    this.scheduleLoop()
    this.onLog?.(`Боты запущены (${options.bots.map((b) => b.label).join(', ')})`)
  }

  pause(): void {
    this.paused = true
    this.clearTimer()
    this.onLog?.('Боты на паузе')
  }

  resume(): void {
    if (!this.running) {
      return
    }
    this.paused = false
    this.scheduleLoop()
    this.onLog?.('Боты продолжены')
  }

  setIntervalMs(ms: number): void {
    this.intervalMs = Math.max(150, ms)
    if (this.running && !this.paused) {
      this.scheduleLoop()
    }
  }

  stop(): void {
    this.clearTimer()
    const current = this.managed
    this.managed = []
    this.running = false
    this.paused = false
    for (const bot of current) {
      bot.socket.disconnect()
    }
  }

  private clearTimer(): void {
    if (this.timer !== null) {
      clearInterval(this.timer)
      this.timer = null
    }
  }

  private scheduleLoop(): void {
    this.clearTimer()
    this.timer = setInterval(() => this.tick(), this.intervalMs)
  }

  private tick(): void {
    if (!this.running || this.paused) {
      return
    }
    for (const bot of this.managed) {
      if (!bot.connected) {
        continue
      }
      const aliveShips = bot.entities.filter(
        (entity) =>
          entity.isAlive &&
          entity.ownerId === bot.config.ownerId &&
          entity.objectType.toLowerCase().includes('ship')
      )
      if (aliveShips.length === 0) {
        continue
      }
      const ship = aliveShips[bot.roundRobin % aliveShips.length]
      bot.roundRobin += 1

      const actionType = pickBotAction(ship, bot.entities, this.availableActions)
      if (!actionType) {
        continue
      }

      bot.socket.sendCommand({
        id: `bot-${Date.now()}-${Math.random().toString(16).slice(2, 8)}`,
        type: actionType,
        game_item_id: Number(ship.id),
        game_id: this.gameId,
        player_id: bot.config.ownerId,
        step: bot.step
      })
    }
  }
}
