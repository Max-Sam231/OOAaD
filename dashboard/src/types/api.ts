export type UserRole = 'Player' | 'Spectator' | 'Admin'

export interface HealthResponse {
  status: string
}

export interface AuthResponse {
  user_id: string
  username: string
  role: UserRole
  token: string
}

export interface UserSummaryDto {
  user_id: string
  username: string
  role: UserRole
  created_at_utc: string
}

export interface GameSummaryDto {
  game_id: string
  thread_index: number
  rules_version: number
  current_step: number
  connections_count: number
  status: string
}

export interface CreateGameRequest {
  game_id: string | null
  rules_json: string
  thread_index: number
  command_limit: number
}

export interface ThreadStateDto {
  index: number
  queue_depth: number
  active_proxies: number
  games: GameSummaryDto[]
}

export interface ClusterExceptionDto {
  timestamp_utc?: string
  game_id?: string
  message?: string
  command?: string
  exception_type?: string
  [key: string]: unknown
}

export interface ClusterStateDto {
  node_name: string
  scope_version: number
  ingress_paused: boolean
  threads: ThreadStateDto[]
  recent_exceptions: ClusterExceptionDto[]
}

export interface PrometheusMetrics {
  spacebattle_messages_total: number
  spacebattle_active_games: number
  spacebattle_queue_depth: number
  spacebattle_errors_total: number
  spacebattle_migrations_total: number
  spacebattle_hot_reloads_total: number
  spacebattle_spectators_total: number
  raw: Record<string, number>
}

export interface TypedValueDto<T = unknown> {
  type: string
  value: T
}

export interface RawEntityProperties {
  ObjectType?: TypedValueDto<string>
  OwnerId?: TypedValueDto<string>
  Position?: TypedValueDto<[number, number]>
  Angle?: TypedValueDto<[number, number]>
  Fuel?: TypedValueDto<number>
  Ammo?: TypedValueDto<number>
  IsAlive?: TypedValueDto<boolean>
  [key: string]: TypedValueDto<unknown> | undefined
}

export interface DecodedEntity {
  id: string
  objectType: string
  ownerId: string
  x: number
  y: number
  angleNumerator: number
  angleDenominator: number
  fuel: number | null
  ammo: number | null
  isAlive: boolean
}

export interface StateServerFrame {
  kind: 'state'
  game_id: string
  step: number
  status: string
  winner: string | null
  objects: Record<string, RawEntityProperties>
}

export interface GameOverServerFrame {
  kind: 'game_over'
  game_id: string
  step: number
  status: string
  winner: string | null
  alive_ships: Record<string, number>
}

export interface ErrorServerFrame {
  kind: 'error'
  code: string
  game_id: string
  message: string
}

export interface GameMigratedServerFrame {
  type: 'game_migrated'
  game_id: string
  target_url: string
}

export type ServerFrame =
  | StateServerFrame
  | GameOverServerFrame
  | ErrorServerFrame
  | GameMigratedServerFrame

export type PlayerCommandType = 'Macro.Move' | 'Macro.Rotate' | 'Macro.Shoot'

export interface OutgoingPlayerCommand {
  id: string
  type: PlayerCommandType
  game_item_id: number
  game_id: string
  player_id: string
  step: number
}

export interface StatusResponse {
  status: string
  [key: string]: unknown
}
