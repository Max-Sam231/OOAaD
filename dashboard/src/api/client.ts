import type {
  AuthResponse,
  ClusterStateDto,
  CreateGameRequest,
  GameSnapshotDto,
  GameSummaryDto,
  HealthResponse,
  MatchReplay,
  PrometheusMetrics,
  ReplayBranchRequest,
  ReplayBranchResponse,
  ReplayFramesResponse,
  ReplaySeekRequest,
  StatusResponse,
  UserRole,
  UserSummaryDto
} from '../types/api'

export class ApiError extends Error {
  readonly status: number
  readonly body: unknown

  constructor(status: number, message: string, body: unknown) {
    super(message)
    this.name = 'ApiError'
    this.status = status
    this.body = body
  }
}

export function normalizeBaseUrl(url: string): string {
  return url.trim().replace(/\/+$/, '')
}

function extractErrorMessage(status: number, body: unknown): string {
  if (typeof body === 'string' && body.trim().length > 0) {
    return body.trim()
  }
  if (body && typeof body === 'object') {
    const record = body as Record<string, unknown>
    for (const key of ['message', 'error', 'title', 'detail']) {
      const value = record[key]
      if (typeof value === 'string' && value.trim().length > 0) {
        return value.trim()
      }
    }
  }
  return `HTTP ${status}`
}

async function requestJson<T>(
  baseUrl: string,
  path: string,
  options: RequestInit = {},
  token?: string | null
): Promise<T> {
  const headers = new Headers(options.headers)
  if (!headers.has('Content-Type') && options.body && typeof options.body === 'string') {
    headers.set('Content-Type', 'application/json')
  }
  if (token) {
    headers.set('Authorization', `Bearer ${token}`)
  }

  const response = await fetch(`${normalizeBaseUrl(baseUrl)}${path}`, {
    ...options,
    headers
  })

  const contentType = response.headers.get('content-type') ?? ''
  const isJson = contentType.includes('application/json')
  const payload: unknown = isJson ? await response.json().catch(() => null) : await response.text()

  if (!response.ok) {
    throw new ApiError(response.status, extractErrorMessage(response.status, payload), payload)
  }

  return payload as T
}

export function parsePrometheusMetrics(text: string): PrometheusMetrics {
  const raw: Record<string, number> = {}
  const lines = text.split(/\r?\n/)
  for (const line of lines) {
    const trimmed = line.trim()
    if (!trimmed || trimmed.startsWith('#')) {
      continue
    }
    const parts = trimmed.split(/\s+/)
    if (parts.length < 2) {
      continue
    }
    const metricToken = parts[0]
    const metricName = metricToken.split('{')[0]
    const value = Number(parts[1])
    if (!Number.isFinite(value)) {
      continue
    }
    raw[metricName] = (raw[metricName] ?? 0) + value
  }

  return {
    spacebattle_messages_total: raw.spacebattle_messages_total ?? 0,
    spacebattle_active_games: raw.spacebattle_active_games ?? 0,
    spacebattle_queue_depth: raw.spacebattle_queue_depth ?? 0,
    spacebattle_errors_total: raw.spacebattle_errors_total ?? 0,
    spacebattle_migrations_total: raw.spacebattle_migrations_total ?? 0,
    spacebattle_hot_reloads_total: raw.spacebattle_hot_reloads_total ?? 0,
    spacebattle_spectators_total: raw.spacebattle_spectators_total ?? 0,
    raw
  }
}

export async function getHealth(baseUrl: string): Promise<HealthResponse> {
  return requestJson<HealthResponse>(baseUrl, '/health')
}

export async function registerUser(
  baseUrl: string,
  username: string,
  password: string,
  role: Extract<UserRole, 'Player' | 'Spectator'>
): Promise<AuthResponse> {
  return requestJson<AuthResponse>(baseUrl, '/auth/register', {
    method: 'POST',
    body: JSON.stringify({ username, password, role })
  })
}

export async function loginUser(
  baseUrl: string,
  username: string,
  password: string
): Promise<AuthResponse> {
  return requestJson<AuthResponse>(baseUrl, '/auth/login', {
    method: 'POST',
    body: JSON.stringify({ username, password })
  })
}

export async function listUsers(baseUrl: string, token: string): Promise<UserSummaryDto[]> {
  return requestJson<UserSummaryDto[]>(baseUrl, '/auth/users', {}, token)
}

export async function createAdmin(
  baseUrl: string,
  username: string,
  password: string,
  token: string
): Promise<AuthResponse> {
  return requestJson<AuthResponse>(
    baseUrl,
    '/auth/admins',
    {
      method: 'POST',
      body: JSON.stringify({ username, password })
    },
    token
  )
}

export async function listGames(baseUrl: string, token?: string | null): Promise<GameSummaryDto[]> {
  return requestJson<GameSummaryDto[]>(baseUrl, '/games', {}, token)
}

export async function getGame(
  baseUrl: string,
  gameId: string,
  token?: string | null
): Promise<GameSummaryDto> {
  return requestJson<GameSummaryDto>(baseUrl, `/games/${encodeURIComponent(gameId)}`, {}, token)
}

export async function createGame(
  baseUrl: string,
  payload: CreateGameRequest,
  token?: string | null
): Promise<GameSummaryDto> {
  return requestJson<GameSummaryDto>(
    baseUrl,
    '/games',
    {
      method: 'POST',
      body: JSON.stringify(payload)
    },
    token
  )
}

export async function createGameFromText(
  baseUrl: string,
  text: string,
  gameId?: string,
  token?: string | null
): Promise<GameSummaryDto> {
  const query = gameId && gameId.trim().length > 0 ? `?gameId=${encodeURIComponent(gameId.trim())}` : ''
  return requestJson<GameSummaryDto>(
    baseUrl,
    `/games/from-text${query}`,
    {
      method: 'POST',
      headers: { 'Content-Type': 'text/plain; charset=utf-8' },
      body: text
    },
    token
  )
}

export async function getClusterState(
  baseUrl: string,
  token?: string | null
): Promise<ClusterStateDto> {
  return requestJson<ClusterStateDto>(baseUrl, '/cluster/state', {}, token)
}

export async function getMetrics(baseUrl: string): Promise<PrometheusMetrics> {
  const response = await fetch(`${normalizeBaseUrl(baseUrl)}/metrics`)
  const text = await response.text()
  if (!response.ok) {
    throw new ApiError(response.status, extractErrorMessage(response.status, text), text)
  }
  return parsePrometheusMetrics(text)
}

export async function migrateThread(
  baseUrl: string,
  gameId: string,
  targetThreadIndex: number,
  token: string
): Promise<StatusResponse> {
  return requestJson<StatusResponse>(
    baseUrl,
    '/migrate/thread',
    {
      method: 'POST',
      body: JSON.stringify({
        game_id: gameId,
        target_thread_index: targetThreadIndex
      })
    },
    token
  )
}

export async function migrateNode(
  baseUrl: string,
  gameId: string,
  targetUrl: string,
  token: string
): Promise<StatusResponse> {
  return requestJson<StatusResponse>(
    baseUrl,
    '/migrate/start',
    {
      method: 'POST',
      body: JSON.stringify({
        game_id: gameId,
        target_url: normalizeBaseUrl(targetUrl)
      })
    },
    token
  )
}

export async function shutdownNode(
  baseUrl: string,
  snapshotPath: string | undefined,
  token: string
): Promise<StatusResponse> {
  const query =
    snapshotPath && snapshotPath.trim().length > 0
      ? `?snapshotPath=${encodeURIComponent(snapshotPath.trim())}`
      : ''
  return requestJson<StatusResponse>(
    baseUrl,
    `/admin/shutdown${query}`,
    { method: 'POST' },
    token
  )
}

export async function hotReloadPlugins(
  baseUrl: string,
  pluginsDir: string | undefined,
  token: string
): Promise<StatusResponse> {
  const query =
    pluginsDir && pluginsDir.trim().length > 0
      ? `?pluginsDir=${encodeURIComponent(pluginsDir.trim())}`
      : ''
  return requestJson<StatusResponse>(
    baseUrl,
    `/admin/hot-reload${query}`,
    { method: 'POST' },
    token
  )
}

export async function getReplay(
  baseUrl: string,
  gameId: string,
  token?: string | null
): Promise<MatchReplay> {
  return requestJson<MatchReplay>(baseUrl, `/replay/${encodeURIComponent(gameId)}`, {}, token)
}

export async function createDemoReplay(
  baseUrl: string,
  token?: string | null
): Promise<MatchReplay> {
  return requestJson<MatchReplay>(baseUrl, '/replay/demo', { method: 'POST' }, token)
}

export async function getReplayFrames(
  baseUrl: string,
  replayJson: string,
  toStep?: number | null,
  rulesConfigOverride?: string | null,
  token?: string | null
): Promise<ReplayFramesResponse> {
  const body: ReplaySeekRequest = {
    replay_json: replayJson
  }
  if (toStep !== undefined && toStep !== null) {
    body.to_step = toStep
  }
  if (rulesConfigOverride && rulesConfigOverride.trim().length > 0) {
    body.rules_config_override = rulesConfigOverride.trim()
  }
  return requestJson<ReplayFramesResponse>(
    baseUrl,
    '/replay/frames',
    {
      method: 'POST',
      body: JSON.stringify(body)
    },
    token
  )
}

export async function seekReplay(
  baseUrl: string,
  replayJson: string,
  toStep?: number | null,
  rulesConfigOverride?: string | null,
  token?: string | null
): Promise<GameSnapshotDto> {
  const body: ReplaySeekRequest = {
    replay_json: replayJson
  }
  if (toStep !== undefined && toStep !== null) {
    body.to_step = toStep
  }
  if (rulesConfigOverride && rulesConfigOverride.trim().length > 0) {
    body.rules_config_override = rulesConfigOverride.trim()
  }
  return requestJson<GameSnapshotDto>(
    baseUrl,
    '/replay/seek',
    {
      method: 'POST',
      body: JSON.stringify(body)
    },
    token
  )
}

export async function branchReplay(
  baseUrl: string,
  replayJson: string,
  newGameId: string,
  toStep?: number | null,
  rulesConfigOverride?: string | null,
  token?: string | null
): Promise<ReplayBranchResponse> {
  const body: ReplayBranchRequest = {
    replay_json: replayJson,
    new_game_id: newGameId.trim()
  }
  if (toStep !== undefined && toStep !== null) {
    body.to_step = toStep
  }
  if (rulesConfigOverride && rulesConfigOverride.trim().length > 0) {
    body.rules_config_override = rulesConfigOverride.trim()
  }
  return requestJson<ReplayBranchResponse>(
    baseUrl,
    '/replay/branch',
    {
      method: 'POST',
      body: JSON.stringify(body)
    },
    token
  )
}

export function buildReplayViewerUrl(baseUrl: string): string {
  return `${normalizeBaseUrl(baseUrl)}/replay/viewer`
}
