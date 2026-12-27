import { computed, reactive } from 'vue'
import type { AuthResponse, UserRole } from '../types/api'
import { normalizeBaseUrl } from '../api/client'

interface StoredSession {
  activeNodeUrl: string
  secondaryNodeUrl: string
  token: string | null
  userId: string | null
  username: string | null
  role: UserRole | null
}

const STORAGE_KEY = 'spacebattle.dashboard.session.v1'

const DEFAULT_SESSION: StoredSession = {
  activeNodeUrl: 'http://127.0.0.1:5001',
  secondaryNodeUrl: 'http://127.0.0.1:5002',
  token: null,
  userId: null,
  username: null,
  role: null
}

const HEX_GUID_RE = /^[0-9a-f]{32}$/i

function loadSession(): StoredSession {
  try {
    if (typeof window === 'undefined' || !window.localStorage) {
      return { ...DEFAULT_SESSION }
    }
    const raw = window.localStorage.getItem(STORAGE_KEY)
    if (!raw) {
      return { ...DEFAULT_SESSION }
    }
    const parsed = JSON.parse(raw) as Partial<StoredSession>
    return {
      activeNodeUrl:
        typeof parsed.activeNodeUrl === 'string' && parsed.activeNodeUrl.trim()
          ? normalizeBaseUrl(parsed.activeNodeUrl)
          : DEFAULT_SESSION.activeNodeUrl,
      secondaryNodeUrl:
        typeof parsed.secondaryNodeUrl === 'string' && parsed.secondaryNodeUrl.trim()
          ? normalizeBaseUrl(parsed.secondaryNodeUrl)
          : DEFAULT_SESSION.secondaryNodeUrl,
      token: typeof parsed.token === 'string' ? parsed.token : null,
      userId: typeof parsed.userId === 'string' ? parsed.userId : null,
      username: typeof parsed.username === 'string' ? parsed.username : null,
      role:
        parsed.role === 'Admin' || parsed.role === 'Player' || parsed.role === 'Spectator'
          ? parsed.role
          : null
    }
  } catch {
    return { ...DEFAULT_SESSION }
  }
}

const state = reactive<StoredSession>(loadSession())
const knownNames = reactive<Record<string, string>>({})

if (state.userId && state.username) {
  knownNames[state.userId] = state.username
}

export function rememberUserName(userId: string | null | undefined, username: string | null | undefined): void {
  if (!userId || !username) {
    return
  }
  const id = userId.trim()
  const name = username.trim()
  if (id && name) {
    knownNames[id] = name
  }
}

export function resolveOwnerName(ownerId: string | null | undefined): string {
  if (!ownerId || !ownerId.trim()) {
    return '—'
  }
  const id = ownerId.trim()
  if (knownNames[id]) {
    return knownNames[id]
  }
  if (state.userId === id && state.username) {
    return state.username
  }
  if (HEX_GUID_RE.test(id)) {
    return `${id.slice(0, 8)}…`
  }
  return id
}

function persist(): void {
  try {
    if (typeof window === 'undefined' || !window.localStorage) {
      return
    }
    window.localStorage.setItem(STORAGE_KEY, JSON.stringify(state))
  } catch {
    return
  }
}

export function useSession() {
  const isAuthenticated = computed(() => Boolean(state.token))
  const isAdmin = computed(() => state.role === 'Admin')

  function setAuth(auth: AuthResponse): void {
    state.token = auth.token
    state.userId = auth.user_id
    state.username = auth.username
    state.role = auth.role
    rememberUserName(auth.user_id, auth.username)
    persist()
  }

  function logout(): void {
    state.token = null
    state.userId = null
    state.username = null
    state.role = null
    persist()
  }

  function setActiveNodeUrl(url: string): void {
    state.activeNodeUrl = normalizeBaseUrl(url)
    persist()
  }

  function setSecondaryNodeUrl(url: string): void {
    state.secondaryNodeUrl = normalizeBaseUrl(url)
    persist()
  }

  return {
    state,
    knownNames,
    isAuthenticated,
    isAdmin,
    setAuth,
    logout,
    setActiveNodeUrl,
    setSecondaryNodeUrl,
    rememberUserName,
    resolveOwnerName
  }
}
