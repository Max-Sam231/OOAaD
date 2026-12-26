function buildShipEntity(
  id: number,
  ownerId: string,
  position: [number, number],
  angle: [number, number],
  speed: number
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
      Fuel: { type: 'System.Int32', value: 100 },
      FuelConsumption: { type: 'System.Int32', value: 1 },
      Ammo: { type: 'System.Int32', value: 5 },
      ProjectileType: { type: 'System.String', value: 'Torpedo' },
      ProjectileSpeed: { type: 'System.Int32', value: 4 },
      IsAlive: { type: 'System.Boolean', value: true }
    }
  }
}

export function buildStandardMatchRulesJson(primaryOwnerId?: string | null): string {
  const owner = primaryOwnerId || 'player-1'
  return JSON.stringify(
    {
      version: '1.0.0',
      entities: [
        buildShipEntity(1, owner, [3, 10], [0, 8], 2),
        buildShipEntity(2, 'player-2', [15, 10], [4, 8], 1),
        buildShipEntity(3, 'player-2', [15, 14], [4, 8], 1)
      ],
      actions: {
        Move: {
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
        },
        Rotate: {
          steps: ['Commands.Rotate'],
          order: []
        },
        Shoot: {
          steps: ['Commands.CheckAmmo', 'Commands.ConsumeAmmo', 'Commands.SpawnEntity'],
          order: [
            'Commands.CheckAmmo before Commands.ConsumeAmmo',
            'Commands.ConsumeAmmo before Commands.SpawnEntity'
          ]
        }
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
  'ДвигатьсяПоПрямой включает Move, BurnFuel',
  'BurnFuel до Move'
].join('\n')
