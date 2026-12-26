function buildShipEntity(
  id: number,
  ownerId: string,
  position: [number, number],
  angle: [number, number],
  speed: number,
  overrides?: {
    fuel?: number
    fuelConsumption?: number
    ammo?: number
  }
) {
  return {
    id,
    properties: {
      ObjectId: { type: 'System.Int32', value: id },
      ObjectType: { type: 'System.String', value: 'Ship' },
      OwnerId: { type: 'System.String', value: ownerId },
      Position: { type: 'SpaceBattle.Lib.Vector', value: position },
      Angle: { type: 'SpaceBattle.Lib.Angle', value: angle },
      AngularVelocity: { type: 'SpaceBattle.Lib.Angle', value: [1, 8] },
      Speed: { type: 'System.Int32', value: speed },
      Fuel: { type: 'System.Int32', value: overrides?.fuel ?? 100 },
      FuelConsumption: { type: 'System.Int32', value: overrides?.fuelConsumption ?? 1 },
      Ammo: { type: 'System.Int32', value: overrides?.ammo ?? 5 },
      ProjectileType: { type: 'System.String', value: 'Torpedo' },
      ProjectileSpeed: { type: 'System.Int32', value: 4 },
      IsAlive: { type: 'System.Boolean', value: true }
    }
  }
}

const MOVE_ACTION = {
  steps: [
    'Commands.CheckFuel',
    'Commands.BurnFuel',
    'Commands.Move',
    'Commands.UpdateSector',
    'Commands.CheckSectorCollisions'
  ],
  order: [
    'Commands.CheckFuel before Commands.BurnFuel',
    'Commands.BurnFuel before Commands.Move',
    'Commands.Move before Commands.UpdateSector',
    'Commands.UpdateSector before Commands.CheckSectorCollisions'
  ]
}

const ROTATE_ACTION = {
  steps: ['Commands.Rotate'],
  order: []
}

const SHOOT_ACTION = {
  steps: ['Commands.CheckAmmo', 'Commands.ConsumeAmmo', 'Commands.SpawnEntity'],
  order: [
    'Commands.CheckAmmo before Commands.ConsumeAmmo',
    'Commands.ConsumeAmmo before Commands.SpawnEntity'
  ]
}

export function buildDefaultMatchEntities(
  primaryOwnerId?: string | null,
  secondaryOwnerId?: string | null
) {
  const owner = primaryOwnerId || 'player-1'
  const secondOwner = secondaryOwnerId || 'player-2'
  return [
    buildShipEntity(1, owner, [3, 10], [0, 8], 2),
    buildShipEntity(2, secondOwner, [15, 10], [4, 8], 1),
    buildShipEntity(3, secondOwner, [15, 14], [4, 8], 1)
  ]
}

export function buildStandardMatchRulesJson(
  primaryOwnerId?: string | null,
  secondaryOwnerId?: string | null
): string {
  return JSON.stringify(
    {
      version: '1.0.0',
      entities: buildDefaultMatchEntities(primaryOwnerId, secondaryOwnerId),
      actions: {
        Move: MOVE_ACTION,
        Rotate: ROTATE_ACTION,
        Shoot: SHOOT_ACTION
      }
    },
    null,
    2
  )
}

export function buildBotBattleRulesJson(alphaOwnerId: string, novaOwnerId: string): string {
  return JSON.stringify(
    {
      version: '1.0.0',
      entities: [
        buildShipEntity(1, alphaOwnerId, [3, 7], [0, 8], 2, { fuel: 100, ammo: 8 }),
        buildShipEntity(2, alphaOwnerId, [3, 13], [0, 8], 2, { fuel: 100, ammo: 8 }),
        buildShipEntity(3, novaOwnerId, [16, 7], [4, 8], 2, { fuel: 100, ammo: 8 }),
        buildShipEntity(4, novaOwnerId, [16, 13], [4, 8], 2, { fuel: 100, ammo: 8 })
      ],
      actions: {
        Move: MOVE_ACTION,
        Rotate: ROTATE_ACTION,
        Shoot: SHOOT_ACTION
      }
    },
    null,
    2
  )
}

export function buildNoWeaponsRulesJson(
  primaryOwnerId?: string | null,
  secondaryOwnerId?: string | null
): string {
  const owner = primaryOwnerId || 'player-1'
  const secondOwner = secondaryOwnerId || 'player-2'
  return JSON.stringify(
    {
      version: '1.0.0',
      entities: [
        buildShipEntity(1, owner, [3, 10], [0, 8], 2),
        buildShipEntity(2, secondOwner, [15, 10], [4, 8], 1),
        buildShipEntity(3, secondOwner, [15, 14], [4, 8], 1)
      ],
      actions: {
        Move: MOVE_ACTION,
        Rotate: ROTATE_ACTION
      }
    },
    null,
    2
  )
}

export function buildLowFuelRulesJson(
  primaryOwnerId?: string | null,
  secondaryOwnerId?: string | null
): string {
  const owner = primaryOwnerId || 'player-1'
  const secondOwner = secondaryOwnerId || 'player-2'
  return JSON.stringify(
    {
      version: '1.0.0',
      entities: [
        buildShipEntity(1, owner, [3, 10], [0, 8], 2, { fuel: 12, fuelConsumption: 3 }),
        buildShipEntity(2, secondOwner, [15, 10], [4, 8], 1, { fuel: 12, fuelConsumption: 3 }),
        buildShipEntity(3, secondOwner, [15, 14], [4, 8], 1, { fuel: 12, fuelConsumption: 3 })
      ],
      actions: {
        Move: MOVE_ACTION,
        Rotate: ROTATE_ACTION,
        Shoot: SHOOT_ACTION
      }
    },
    null,
    2
  )
}

export const STANDARD_MATCH_RULES_JSON = buildStandardMatchRulesJson()

export const RUSSIAN_DSL_PRESET = [
  'В игре есть Корабль, Ракета, Метеорит',
  '',
  'Корабль может ДвигатьсяПоПрямой, Вращаться, Стрелять',
  'Ракета может ДвигатьсяПоПрямой',
  'ДвигатьсяПоПрямой включает CheckFuel, BurnFuel, Move, UpdateSector, CheckSectorCollisions',
  'Вращаться включает Rotate',
  'Стрелять включает CheckAmmo, ConsumeAmmo, SpawnEntity',
  'CheckFuel до BurnFuel',
  'BurnFuel до Move',
  'Move до UpdateSector',
  'UpdateSector до CheckSectorCollisions',
  'CheckAmmo до ConsumeAmmo',
  'ConsumeAmmo до SpawnEntity'
].join('\n')
