import { afterEach, describe, expect, it, vi } from 'vitest'
import {
  branchReplay,
  buildReplayViewerUrl,
  createDemoReplay,
  getReplay,
  getReplayFrames,
  listGames,
  parsePrometheusMetrics,
  seekReplay
} from '../api/client'
import { buildStandardMatchRulesJson } from '../data/presets'

afterEach(() => {
  vi.unstubAllGlobals()
})

describe('parsePrometheusMetrics', () => {
  it('parses all spacebattle counters and ignores comments', () => {
    const sample = [
      '# HELP spacebattle_messages_total Total messages',
      '# TYPE spacebattle_messages_total counter',
      'spacebattle_messages_total 42',
      'spacebattle_active_games 3',
      'spacebattle_queue_depth{thread="0"} 5',
      'spacebattle_queue_depth{thread="1"} 2',
      'spacebattle_errors_total 1',
      'spacebattle_migrations_total 4',
      'spacebattle_hot_reloads_total 2',
      'spacebattle_spectators_total 6'
    ].join('\n')

    const parsed = parsePrometheusMetrics(sample)
    expect(parsed.spacebattle_messages_total).toBe(42)
    expect(parsed.spacebattle_active_games).toBe(3)
    expect(parsed.spacebattle_queue_depth).toBe(7)
    expect(parsed.spacebattle_errors_total).toBe(1)
    expect(parsed.spacebattle_migrations_total).toBe(4)
    expect(parsed.spacebattle_hot_reloads_total).toBe(2)
    expect(parsed.spacebattle_spectators_total).toBe(6)
  })
})

describe('REST client auth and errors', () => {
  it('sends bearer authorization header when token is provided', async () => {
    const fetchMock = vi.fn().mockResolvedValue(
      new Response(JSON.stringify([]), {
        status: 200,
        headers: { 'content-type': 'application/json' }
      })
    )
    vi.stubGlobal('fetch', fetchMock)

    await listGames('http://127.0.0.1:5001/', 'jwt-token-123')

    expect(fetchMock).toHaveBeenCalledTimes(1)
    const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit]
    expect(url).toBe('http://127.0.0.1:5001/games')
    const headers = init.headers as Headers
    expect(headers.get('Authorization')).toBe('Bearer jwt-token-123')
  })

  it('extracts error message from json error response', async () => {
    const fetchMock = vi.fn().mockResolvedValue(
      new Response(JSON.stringify({ message: 'Forbidden role' }), {
        status: 403,
        headers: { 'content-type': 'application/json' }
      })
    )
    vi.stubGlobal('fetch', fetchMock)

    await expect(listGames('http://127.0.0.1:5001', 'bad')).rejects.toMatchObject({
      status: 403,
      message: 'Forbidden role'
    })
  })
})

describe('Replay API client', () => {
  it('fetches replay by gameId and builds viewer URL', async () => {
    const fetchMock = vi.fn().mockResolvedValue(
      new Response(JSON.stringify({ schema_version: 1, initial_snapshot: {}, commands: [] }), {
        status: 200,
        headers: { 'content-type': 'application/json' }
      })
    )
    vi.stubGlobal('fetch', fetchMock)

    await getReplay('http://127.0.0.1:5001/', 'demo match')
    expect(fetchMock).toHaveBeenCalledWith(
      'http://127.0.0.1:5001/replay/demo%20match',
      expect.any(Object)
    )
    expect(buildReplayViewerUrl('http://127.0.0.1:5001/')).toBe(
      'http://127.0.0.1:5001/replay/viewer'
    )
  })

  it('calls demo, frames, seek, and branch endpoints with expected payloads', async () => {
    const fetchMock = vi.fn().mockImplementation(() =>
      Promise.resolve(
        new Response(JSON.stringify({ status: 'branched', frames: [] }), {
          status: 200,
          headers: { 'content-type': 'application/json' }
        })
      )
    )
    vi.stubGlobal('fetch', fetchMock)

    await createDemoReplay('http://127.0.0.1:5001')
    await getReplayFrames('http://127.0.0.1:5001', '{}', 5, '{"a":1}')
    await seekReplay('http://127.0.0.1:5001', '{}', 3)
    await branchReplay('http://127.0.0.1:5001', '{}', 'branch-1', 4, '{"b":2}')

    expect(fetchMock).toHaveBeenCalledTimes(4)
    expect(fetchMock.mock.calls[0][0]).toBe('http://127.0.0.1:5001/replay/demo')
    expect(fetchMock.mock.calls[1][0]).toBe('http://127.0.0.1:5001/replay/frames')
    expect(JSON.parse((fetchMock.mock.calls[1][1] as RequestInit).body as string)).toEqual({
      replay_json: '{}',
      to_step: 5,
      rules_config_override: '{"a":1}'
    })
    expect(fetchMock.mock.calls[2][0]).toBe('http://127.0.0.1:5001/replay/seek')
    expect(JSON.parse((fetchMock.mock.calls[2][1] as RequestInit).body as string)).toEqual({
      replay_json: '{}',
      to_step: 3
    })
    expect(fetchMock.mock.calls[3][0]).toBe('http://127.0.0.1:5001/replay/branch')
    expect(JSON.parse((fetchMock.mock.calls[3][1] as RequestInit).body as string)).toEqual({
      replay_json: '{}',
      new_game_id: 'branch-1',
      to_step: 4,
      rules_config_override: '{"b":2}'
    })
  })
})

describe('buildStandardMatchRulesJson', () => {
  it('builds GameRulesParserBuilder-compatible rules with primary owner', () => {
    const parsed = JSON.parse(buildStandardMatchRulesJson('user-123'))
    expect(parsed.version).toBe('1.0.0')
    expect(parsed.entities).toHaveLength(3)
    expect(parsed.entities[0].id).toBe(1)
    expect(parsed.entities[0].properties).toMatchObject({
      ObjectId: { type: 'System.Int32', value: 1 },
      ObjectType: { type: 'System.String', value: 'Ship' },
      OwnerId: { type: 'System.String', value: 'user-123' },
      Position: { type: 'SpaceBattle.Lib.Vector', value: [3, 10] }
    })
    expect(parsed.entities[1].properties.OwnerId.value).toBe('player-2')
    expect(parsed.entities[2].properties.OwnerId.value).toBe('player-2')
    expect(parsed.actions.Move.steps).toContain('Commands.Move')
    expect(parsed.actions.Rotate.steps).toEqual(['Commands.Rotate'])
    expect(parsed.actions.Shoot.steps).toContain('Commands.SpawnEntity')
  })
})
