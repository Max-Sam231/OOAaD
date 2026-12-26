import { afterEach, describe, expect, it, vi } from 'vitest'
import { listGames, parsePrometheusMetrics } from '../api/client'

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
