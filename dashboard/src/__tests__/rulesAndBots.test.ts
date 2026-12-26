import { afterEach, describe, expect, it, vi } from 'vitest'
import { extractActionsFromRulesJson } from '../api/rulesInspector'
import { pickBotAction, TurnBasedBotClient } from '../api/botSimulation'
import { buildLowFuelRulesJson, buildNoWeaponsRulesJson } from '../data/presets'
import type { DecodedEntity } from '../types/api'

class FakeWebSocket {
  static OPEN = 1
  static instances: FakeWebSocket[] = []

  url: string
  readyState = FakeWebSocket.OPEN
  sent: string[] = []
  onopen: (() => void) | null = null
  onmessage: ((event: { data: string }) => void) | null = null
  onerror: (() => void) | null = null
  onclose: (() => void) | null = null

  constructor(url: string) {
    this.url = url
    FakeWebSocket.instances.push(this)
  }

  send(data: string): void {
    this.sent.push(data)
  }

  close(): void {
    this.readyState = 3
    this.onclose?.()
  }
}

function makeEntity(overrides: Partial<DecodedEntity> = {}): DecodedEntity {
  return {
    id: '1',
    objectType: 'Ship',
    ownerId: 'bot-alpha',
    x: 10,
    y: 10,
    angleNumerator: 0,
    angleDenominator: 8,
    speed: 2,
    fuel: 100,
    ammo: 5,
    isAlive: true,
    extraProperties: {},
    ...overrides
  }
}

describe('extractActionsFromRulesJson', () => {
  it('omits Shoot when Shoot is absent from rules actions', () => {
    const json = buildNoWeaponsRulesJson('p1', 'p2')
    const actions = extractActionsFromRulesJson(json)
    expect(actions.map((a) => a.commandType)).toEqual(['Macro.Move', 'Macro.Rotate'])
    expect(actions.some((a) => a.name === 'Shoot')).toBe(false)
  })

  it('maps custom TurnAndBurn action to Macro.TurnAndBurn', () => {
    const json = JSON.stringify({
      actions: {
        TurnAndBurn: { steps: ['Commands.Rotate', 'Commands.Move'], order: [] }
      }
    })
    const actions = extractActionsFromRulesJson(json)
    expect(actions).toEqual([
      {
        name: 'TurnAndBurn',
        commandType: 'Macro.TurnAndBurn',
        label: 'TurnAndBurn',
        variant: 'default'
      }
    ])
  })

  it('returns empty array for invalid or missing actions', () => {
    expect(extractActionsFromRulesJson('not json')).toEqual([])
    expect(extractActionsFromRulesJson('{}')).toEqual([])
    expect(extractActionsFromRulesJson(null)).toEqual([])
  })
})

describe('pickBotAction', () => {
  it('turns near arena bounds when Rotate is available', () => {
    const actions = extractActionsFromRulesJson(buildNoWeaponsRulesJson())
    const ship = makeEntity({ x: 1, y: 10 })
    expect(pickBotAction(ship, [ship], actions, () => 0.1)).toBe('Macro.Rotate')
  })

  it('never picks Shoot when Shoot is unavailable or ammo is 0', () => {
    const noShoot = extractActionsFromRulesJson(buildNoWeaponsRulesJson())
    const ship = makeEntity({ ammo: 5 })
    expect(pickBotAction(ship, [ship], noShoot, () => 0.01)).toBe('Macro.Move')

    const withShoot = extractActionsFromRulesJson(buildLowFuelRulesJson())
    const emptyAmmo = makeEntity({ ammo: 0 })
    expect(pickBotAction(emptyAmmo, [emptyAmmo], withShoot, () => 0.01)).toBe('Macro.Move')
  })
})

describe('presets', () => {
  it('buildNoWeaponsRulesJson omits Shoot and buildLowFuelRulesJson sets low fuel', () => {
    const noWeapons = JSON.parse(buildNoWeaponsRulesJson('a', 'b'))
    expect(noWeapons.actions.Shoot).toBeUndefined()
    expect(noWeapons.entities[1].properties.OwnerId.value).toBe('b')

    const lowFuel = JSON.parse(buildLowFuelRulesJson('a', 'b'))
    expect(lowFuel.entities[0].properties.Fuel.value).toBe(12)
    expect(lowFuel.entities[0].properties.FuelConsumption.value).toBe(3)
  })
})

describe('TurnBasedBotClient', () => {
  afterEach(() => {
    FakeWebSocket.instances = []
    vi.useRealTimers()
    vi.unstubAllGlobals()
  })

  it('does not auto-fire without playOneTurn', () => {
    vi.useFakeTimers()
    vi.stubGlobal('WebSocket', FakeWebSocket)

    const client = new TurnBasedBotClient()
    client.connect('http://127.0.0.1:5001', 'g-1', 'bot-nova', 'tok-nova')
    const ws = FakeWebSocket.instances[0]
    ws.onopen?.()
    ws.onmessage?.({
      data: JSON.stringify({
        kind: 'state',
        game_id: 'g-1',
        step: 1,
        status: 'running',
        winner: null,
        objects: {
          '2': {
            ObjectType: { type: 'System.String', value: 'Ship' },
            OwnerId: { type: 'System.String', value: 'bot-nova' },
            Position: { type: 'SpaceBattle.Lib.Vector', value: [10, 10] },
            Angle: { type: 'SpaceBattle.Lib.Angle', value: [4, 8] },
            Fuel: { type: 'System.Int32', value: 100 },
            Ammo: { type: 'System.Int32', value: 5 },
            IsAlive: { type: 'System.Boolean', value: true }
          }
        }
      })
    })

    vi.advanceTimersByTime(5000)
    expect(ws.sent).toHaveLength(0)

    client.disconnect()
  })

  it('sends exactly 1 command for an alive bot ship on playOneTurn', () => {
    vi.stubGlobal('WebSocket', FakeWebSocket)
    const actions = extractActionsFromRulesJson(buildNoWeaponsRulesJson())

    const client = new TurnBasedBotClient()
    client.connect('http://127.0.0.1:5001', 'g-1', 'bot-nova', 'tok-nova')
    const ws = FakeWebSocket.instances[0]
    ws.onopen?.()

    const entities: DecodedEntity[] = [
      makeEntity({ id: '1', ownerId: 'player-1', isAlive: true }),
      makeEntity({ id: '2', ownerId: 'bot-nova', isAlive: false }),
      makeEntity({ id: '3', ownerId: 'bot-nova', isAlive: true })
    ]

    const sent = client.playOneTurn(entities, 4, actions)
    expect(sent).toBe(true)
    expect(ws.sent).toHaveLength(1)

    const payload = JSON.parse(ws.sent[0]) as Record<string, unknown>
    expect(payload.game_id).toBe('g-1')
    expect(payload.player_id).toBe('bot-nova')
    expect(payload.game_item_id).toBe(3)
    expect(payload.step).toBe(4)
    expect(['Macro.Move', 'Macro.Rotate']).toContain(payload.type)

    client.disconnect()
  })

  it('returns false when no alive bot ship exists', () => {
    vi.stubGlobal('WebSocket', FakeWebSocket)
    const actions = extractActionsFromRulesJson(buildNoWeaponsRulesJson())

    const client = new TurnBasedBotClient()
    client.connect('http://127.0.0.1:5001', 'g-1', 'bot-nova', 'tok-nova')
    const ws = FakeWebSocket.instances[0]
    ws.onopen?.()

    const entities: DecodedEntity[] = [
      makeEntity({ id: '1', ownerId: 'player-1', isAlive: true }),
      makeEntity({ id: '2', ownerId: 'bot-nova', isAlive: false })
    ]

    expect(client.playOneTurn(entities, 2, actions)).toBe(false)
    expect(ws.sent).toHaveLength(0)

    client.disconnect()
  })
})
