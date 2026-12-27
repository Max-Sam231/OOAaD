import { buildDefaultMatchEntities } from '../data/presets'
import type { ActionIntent, DynamicActionSpec } from '../types/api'

const ENTITIES_PREFIX = 'В игре есть '

interface ActionDraft {
  steps: string[]
  order: string[]
  hasExplicitSteps: boolean
}

function trySplitTwo(line: string, separator: string): [string, string] | null {
  const parts = line.split(separator)
  if (parts.length === 2) {
    return [parts[0].trim(), parts[1].trim()]
  }
  return null
}

function parseList(rawList: string): string[] {
  const parts = rawList.split(',')
  const result: string[] = []
  for (const part of parts) {
    const item = part.trim()
    if (item.length === 0) {
      throw new Error(`Пустой элемент списка в «${rawList}».`)
    }
    result.push(item)
  }
  return result
}

function normalizeStep(step: string): string {
  return step.includes('.') ? step : `Commands.${step}`
}

export function compileRussianDslWithShips(
  dslText: string,
  primaryOwnerId?: string | null,
  secondaryOwnerId?: string | null
): string {
  if (!dslText || dslText.trim().length === 0) {
    throw new Error('Текст правил DSL не должен быть пустым.')
  }

  const templates = new Map<string, Record<string, { type: string; value: string }>>()
  const allowedByEntity = new Map<string, string[]>()
  const actions = new Map<string, ActionDraft>()
  const orderConstraints: Array<{ normA: string; normB: string; line: string }> = []

  for (const rawLine of dslText.split('\n')) {
    const line = rawLine.trim()
    if (line.length === 0) {
      continue
    }

    if (line.startsWith(ENTITIES_PREFIX)) {
      for (const entity of parseList(line.slice(ENTITIES_PREFIX.length))) {
        if (!templates.has(entity)) {
          templates.set(entity, {})
        }
        if (!allowedByEntity.has(entity)) {
          allowedByEntity.set(entity, [])
        }
      }
      continue
    }

    const canParts = trySplitTwo(line, ' может ')
    if (canParts) {
      const [entityName, actionsText] = canParts
      if (!templates.has(entityName)) {
        throw new Error(`Неизвестная сущность «${entityName}».`)
      }
      const entityActions = allowedByEntity.get(entityName)!
      for (const actionName of parseList(actionsText)) {
        if (!entityActions.includes(actionName)) {
          entityActions.push(actionName)
        }
        if (!actions.has(actionName)) {
          actions.set(actionName, {
            steps: [normalizeStep(actionName)],
            order: [],
            hasExplicitSteps: false
          })
        }
      }
      continue
    }

    const includesParts = trySplitTwo(line, ' включает ')
    if (includesParts) {
      const [actionName, stepsText] = includesParts
      const existing = actions.get(actionName)
      if (existing && existing.hasExplicitSteps) {
        throw new Error(`Дублирующееся действие «${actionName}».`)
      }
      const normalizedSteps = parseList(stepsText).map(normalizeStep)
      actions.set(actionName, {
        steps: normalizedSteps,
        order: [],
        hasExplicitSteps: true
      })
      continue
    }

    const beforeParts = trySplitTwo(line, ' до ')
    if (beforeParts) {
      const [firstStepText, secondStepText] = beforeParts
      orderConstraints.push({
        normA: normalizeStep(firstStepText),
        normB: normalizeStep(secondStepText),
        line
      })
      continue
    }

    throw new Error(`Нераспознанная строка правил: «${line}».`)
  }

  for (const [entity, list] of allowedByEntity.entries()) {
    if (list.length > 0) {
      templates.get(entity)!.AllowedActions = {
        type: 'System.String',
        value: list.join(',')
      }
    }
  }

  for (const item of orderConstraints) {
    const constraint = `${item.normA} before ${item.normB}`
    let matched = false
    for (const action of actions.values()) {
      if (action.steps.includes(item.normA) && action.steps.includes(item.normB)) {
        action.order.push(constraint)
        matched = true
      }
    }
    if (!matched) {
      throw new Error(`Ограничение порядка «${item.line}» не подходит ни к одному действию.`)
    }
  }

  const serializedTemplates: Record<string, Record<string, { type: string; value: string }>> = {}
  for (const [entity, props] of templates.entries()) {
    serializedTemplates[entity] = props
  }

  const serializedActions: Record<string, { steps: string[]; order: string[] }> = {}
  for (const [actionName, draft] of actions.entries()) {
    serializedActions[actionName] = {
      steps: draft.steps,
      order: draft.order
    }
  }

  return JSON.stringify({
    version: '1.0.0',
    templates: serializedTemplates,
    entities: buildDefaultMatchEntities(primaryOwnerId, secondaryOwnerId),
    actions: serializedActions
  })
}

const KNOWN_ACTIONS: Record<string, Omit<DynamicActionSpec, 'name' | 'commandType'>> = {
  Move: { label: 'Движение', hotkey: 'W', variant: 'primary', intent: 'move' },
  Rotate: { label: 'Поворот', hotkey: 'R', variant: 'default', intent: 'rotate' },
  Shoot: { label: 'Выстрел', hotkey: 'Space', variant: 'danger', intent: 'shoot' }
}

function inferIntentFromSteps(steps: unknown): ActionIntent | undefined {
  if (!Array.isArray(steps)) {
    return undefined
  }
  const normalized = steps.filter((s): s is string => typeof s === 'string')
  const hasMove = normalized.includes('Commands.Move') || normalized.includes('Move')
  const hasRotate = normalized.includes('Commands.Rotate') || normalized.includes('Rotate')
  const hasShoot = normalized.includes('Commands.SpawnEntity') || normalized.includes('SpawnEntity')
  if (hasShoot) {
    return 'shoot'
  }
  if (hasMove && !hasRotate) {
    return 'move'
  }
  if (hasRotate && !hasMove) {
    return 'rotate'
  }
  return undefined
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

  return Object.entries(actions as Record<string, unknown>).map(([name, definition]) => {
    const known = KNOWN_ACTIONS[name]
    if (known) {
      return {
        name,
        commandType: `Macro.${name}`,
        label: known.label,
        hotkey: known.hotkey,
        variant: known.variant,
        intent: known.intent
      }
    }

    const steps =
      definition && typeof definition === 'object' && !Array.isArray(definition)
        ? (definition as Record<string, unknown>).steps
        : undefined
    const inferred = inferIntentFromSteps(steps)
    if (inferred === 'move') {
      return {
        name,
        commandType: `Macro.${name}`,
        label: name,
        hotkey: 'W',
        variant: 'primary',
        intent: 'move'
      }
    }
    if (inferred === 'rotate') {
      return {
        name,
        commandType: `Macro.${name}`,
        label: name,
        hotkey: 'R',
        variant: 'default',
        intent: 'rotate'
      }
    }
    if (inferred === 'shoot') {
      return {
        name,
        commandType: `Macro.${name}`,
        label: name,
        hotkey: 'Space',
        variant: 'danger',
        intent: 'shoot'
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
