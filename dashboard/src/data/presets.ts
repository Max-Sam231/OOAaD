export const STANDARD_MATCH_RULES_JSON = JSON.stringify(
  {
    objects: {
      '1': {
        ObjectType: { type: 'System.String', value: 'Ship' },
        OwnerId: { type: 'System.String', value: 'player-1' },
        Position: { type: 'SpaceBattle.Lib.Vector', value: [2, 5] },
        Velocity: { type: 'SpaceBattle.Lib.Vector', value: [1, 0] },
        Angle: { type: 'SpaceBattle.Lib.Angle', value: [0, 8] },
        AngleVelocity: { type: 'SpaceBattle.Lib.Angle', value: [1, 8] },
        Fuel: { type: 'System.Int32', value: 100 },
        FuelConsumption: { type: 'System.Int32', value: 1 },
        Ammo: { type: 'System.Int32', value: 5 },
        IsAlive: { type: 'System.Boolean', value: true }
      },
      '2': {
        ObjectType: { type: 'System.String', value: 'Ship' },
        OwnerId: { type: 'System.String', value: 'player-2' },
        Position: { type: 'SpaceBattle.Lib.Vector', value: [16, 5] },
        Velocity: { type: 'SpaceBattle.Lib.Vector', value: [-1, 0] },
        Angle: { type: 'SpaceBattle.Lib.Angle', value: [4, 8] },
        AngleVelocity: { type: 'SpaceBattle.Lib.Angle', value: [1, 8] },
        Fuel: { type: 'System.Int32', value: 100 },
        FuelConsumption: { type: 'System.Int32', value: 1 },
        Ammo: { type: 'System.Int32', value: 5 },
        IsAlive: { type: 'System.Boolean', value: true }
      }
    }
  },
  null,
  2
)

export const RUSSIAN_DSL_PRESET = [
  'В игре есть Корабль, Ракета, Метеорит',
  '',
  'Корабль может ДвигатьсяПоПрямой, Вращаться, Стрелять',
  'Ракета может ДвигатьсяПоПрямой',
  'ДвигатьсяПоПрямой включает Move, BurnFuel',
  'BurnFuel до Move'
].join('\n')
