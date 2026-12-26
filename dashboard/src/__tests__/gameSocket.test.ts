import { describe, expect, it } from 'vitest'
import {
  buildWebSocketUrl,
  decodeEntities,
  decodeSnapshotEntities,
  parseServerFrame
} from '../api/gameSocket'

describe('parseServerFrame', () => {
  it('parses state frame', () => {
    const raw = JSON.stringify({
      kind: 'state',
      game_id: 'g-1',
      step: 12,
      status: 'running',
      winner: null,
      objects: {
        '1': {
          ObjectType: { type: 'System.String', value: 'Ship' },
          OwnerId: { type: 'System.String', value: 'player-1' },
          Position: { type: 'SpaceBattle.Lib.Vector', value: [3, 4] },
          Angle: { type: 'SpaceBattle.Lib.Angle', value: [2, 8] },
          Fuel: { type: 'System.Int32', value: 90 },
          Ammo: { type: 'System.Int32', value: 4 },
          IsAlive: { type: 'System.Boolean', value: true }
        }
      }
    })
    const frame = parseServerFrame(raw)
    expect(frame).not.toBeNull()
    expect(frame && 'kind' in frame && frame.kind).toBe('state')
    if (frame && 'kind' in frame && frame.kind === 'state') {
      const entities = decodeEntities(frame.objects)
      expect(entities).toHaveLength(1)
      expect(entities[0]).toEqual({
        id: '1',
        objectType: 'Ship',
        ownerId: 'player-1',
        x: 3,
        y: 4,
        angleNumerator: 2,
        angleDenominator: 8,
        speed: null,
        fuel: 90,
        ammo: 4,
        isAlive: true,
        extraProperties: {}
      })
    }
  })

  it('parses game_over frame', () => {
    const raw = JSON.stringify({
      kind: 'game_over',
      game_id: 'g-1',
      step: 20,
      status: 'finished',
      winner: 'player-2',
      alive_ships: { 'player-1': 0, 'player-2': 1 }
    })
    const frame = parseServerFrame(raw)
    expect(frame).toEqual({
      kind: 'game_over',
      game_id: 'g-1',
      step: 20,
      status: 'finished',
      winner: 'player-2',
      alive_ships: { 'player-1': 0, 'player-2': 1 }
    })
  })

  it('parses error frame', () => {
    const raw = JSON.stringify({
      kind: 'error',
      code: 'NOT_FOUND',
      game_id: 'g-1',
      message: 'Game missing'
    })
    const frame = parseServerFrame(raw)
    expect(frame).toEqual({
      kind: 'error',
      code: 'NOT_FOUND',
      game_id: 'g-1',
      message: 'Game missing'
    })
  })

  it('parses game_migrated frame using type discriminator', () => {
    const raw = JSON.stringify({
      type: 'game_migrated',
      game_id: 'g-1',
      target_url: 'http://127.0.0.1:5002'
    })
    const frame = parseServerFrame(raw)
    expect(frame).toEqual({
      type: 'game_migrated',
      game_id: 'g-1',
      target_url: 'http://127.0.0.1:5002'
    })
  })

  it('builds ws url with query params', () => {
    const url = buildWebSocketUrl('http://127.0.0.1:5001/', 'g-1', 'player', 'tok')
    expect(url).toBe('ws://127.0.0.1:5001/ws?gameId=g-1&mode=player&token=tok')
  })

  it('decodes replay GameSnapshot items identically to WebSocket state objects', () => {
    const entities = decodeSnapshotEntities({
      items: {
        '7': {
          ObjectType: { type: 'System.String', value: 'Ship' },
          OwnerId: { type: 'System.String', value: 'player-2' },
          Position: { type: 'SpaceBattle.Lib.Vector', value: [10, 12] },
          Angle: { type: 'SpaceBattle.Lib.Angle', value: [1, 8] },
          Fuel: { type: 'System.Int32', value: 40 },
          Ammo: { type: 'System.Int32', value: 3 },
          IsAlive: { type: 'System.Boolean', value: true }
        }
      }
    })

    expect(entities).toEqual([
      {
        id: '7',
        objectType: 'Ship',
        ownerId: 'player-2',
        x: 10,
        y: 12,
        angleNumerator: 1,
        angleDenominator: 8,
        speed: null,
        fuel: 40,
        ammo: 3,
        isAlive: true,
        extraProperties: {}
      }
    ])
  })
})
