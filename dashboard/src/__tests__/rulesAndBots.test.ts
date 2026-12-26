import { describe, expect, it } from 'vitest'
import { extractActionsFromRulesJson } from '../api/rulesInspector'
import { pickBotAction } from '../api/botSimulation'
import { buildLowFuelRulesJson, buildNoWeaponsRulesJson } from '../data/presets'
import type { DecodedEntity } from '../types/api'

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
