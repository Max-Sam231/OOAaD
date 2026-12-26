import type { DynamicActionSpec } from '../types/api'

const KNOWN_ACTIONS: Record<string, Omit<DynamicActionSpec, 'name' | 'commandType'>> = {
  Move: { label: 'Движение', hotkey: 'W', variant: 'primary' },
  Rotate: { label: 'Поворот', hotkey: 'R', variant: 'default' },
  Shoot: { label: 'Выстрел', hotkey: 'Space', variant: 'danger' }
}

export function extractActionsFromRulesJson(rulesJson: string | null | undefined): DynamicActionSpec[] {
  if (!rulesJson || typeof rulesJson !== 'string') {
    return []
  }

  let parsed: unknown
  try {
    parsed = JSON.parse(rulesJson)
  } catch {
    return []
  }

  if (!parsed || typeof parsed !== 'object') {
    return []
  }

  const actions = (parsed as Record<string, unknown>).actions
  if (!actions || typeof actions !== 'object' || Array.isArray(actions)) {
    return []
  }

  return Object.keys(actions as Record<string, unknown>).map((name) => {
    const known = KNOWN_ACTIONS[name]
    if (known) {
      return {
        name,
        commandType: `Macro.${name}`,
        label: known.label,
        hotkey: known.hotkey,
        variant: known.variant
      }
    }
    return {
      name,
      commandType: `Macro.${name}`,
      label: name,
      variant: 'default'
    }
  })
}
