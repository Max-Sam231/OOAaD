import { markRaw, shallowReactive } from 'vue'
import { createGame } from '../api/client'
import { BotSimulationController, ensureBotAccount } from '../api/botSimulation'
import { extractActionsFromRulesJson } from '../api/rulesInspector'
import { buildBotBattleRulesJson } from '../data/presets'

export type LiveBotMatchStatus = 'running' | 'paused' | 'finished'

export interface LiveBotMatch {
  gameId: string
  threadIndex: number
  controller: BotSimulationController
  paused: boolean
  intervalMs: number
  status: LiveBotMatchStatus
}

const matches = shallowReactive(new Map<string, LiveBotMatch>())

export function useLiveMatches() {
  async function startBotMatch(
    baseUrl: string,
    authToken?: string | null,
    threadIndex = 0,
    options?: {
      intervalMs?: number
      commandLimit?: number
      onLog?: (message: string) => void
    }
  ): Promise<string> {
    const alpha = await ensureBotAccount(baseUrl, 'bot-alpha', 'BotAlpha!234')
    const nova = await ensureBotAccount(baseUrl, 'bot-nova', 'BotNova!234')
    const matchRules = buildBotBattleRulesJson(alpha.user_id, nova.user_id)
    const created = await createGame(
      baseUrl,
      {
        game_id: null,
        rules_json: matchRules,
        thread_index: threadIndex,
        command_limit: options?.commandLimit ?? 1000
      },
      authToken ?? alpha.token
    )

    const actions = extractActionsFromRulesJson(matchRules)
    const intervalMs = Math.max(150, options?.intervalMs ?? 500)
    const controller = new BotSimulationController()

    const entry = shallowReactive<LiveBotMatch>({
      gameId: created.game_id,
      threadIndex,
      controller: markRaw(controller),
      paused: false,
      intervalMs,
      status: 'running'
    })

    matches.set(created.game_id, entry)

    controller.start({
      baseUrl,
      gameId: created.game_id,
      bots: [
        { ownerId: alpha.user_id, token: alpha.token, label: 'bot-alpha' },
        { ownerId: nova.user_id, token: nova.token, label: 'bot-nova' }
      ],
      availableActions: actions,
      intervalMs,
      onLog: options?.onLog,
      onGameOver: () => {
        const current = matches.get(created.game_id)
        if (current) {
          current.paused = false
          current.status = 'finished'
        }
      }
    })

    return created.game_id
  }

  function togglePause(gameId: string): void {
    const match = matches.get(gameId)
    if (!match || match.status === 'finished') {
      return
    }
    if (match.paused) {
      match.controller.resume()
      match.paused = false
      match.status = 'running'
    } else {
      match.controller.pause()
      match.paused = true
      match.status = 'paused'
    }
  }

  function setSpeed(gameId: string, intervalMs: number): void {
    const match = matches.get(gameId)
    if (!match) {
      return
    }
    const clamped = Math.max(150, intervalMs)
    match.intervalMs = clamped
    match.controller.setIntervalMs(clamped)
  }

  function stopMatch(gameId: string): void {
    const match = matches.get(gameId)
    if (!match) {
      return
    }
    match.controller.stop()
    matches.delete(gameId)
  }

  function stopAll(): void {
    for (const match of matches.values()) {
      match.controller.stop()
    }
    matches.clear()
  }

  function getMatch(gameId: string): LiveBotMatch | undefined {
    return matches.get(gameId)
  }

  function isBotRunning(gameId: string): boolean {
    const match = matches.get(gameId)
    return Boolean(match && match.status !== 'finished' && match.controller.isRunning())
  }

  return {
    matches,
    startBotMatch,
    togglePause,
    setSpeed,
    stopMatch,
    stopAll,
    getMatch,
    isBotRunning
  }
}
