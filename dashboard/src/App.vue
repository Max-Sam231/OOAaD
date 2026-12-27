<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref } from 'vue'
import { getClusterState, getHealth, getMetrics } from './api/client'
import { useSession } from './composables/useSession'
import { useTheme } from './composables/useTheme'
import type { UserRole } from './types/api'
import PlayTab from './components/PlayTab.vue'
import MatchesTab from './components/MatchesTab.vue'
import ReplayTab from './components/ReplayTab.vue'
import ClusterTab from './components/ClusterTab.vue'
import MetricsTab from './components/MetricsTab.vue'
import AdminTab from './components/AdminTab.vue'

type TabId = 'play' | 'matches' | 'replays' | 'cluster' | 'metrics' | 'admin'

const tabs: { id: TabId; label: string }[] = [
  { id: 'play', label: 'Игра' },
  { id: 'matches', label: 'Матчи' },
  { id: 'replays', label: 'Реплеи' },
  { id: 'cluster', label: 'Кластер' },
  { id: 'metrics', label: 'Метрики' },
  { id: 'admin', label: 'Доступ' }
]

const validTabIds = new Set<TabId>(tabs.map((t) => t.id))

function parseTabFromHash(): TabId {
  if (typeof window === 'undefined') {
    return 'play'
  }
  const raw = window.location.hash.replace(/^#/, '') as TabId
  return validTabIds.has(raw) ? raw : 'play'
}

function writeTabHash(tab: TabId): void {
  if (typeof window === 'undefined') {
    return
  }
  const nextHash = `#${tab}`
  if (window.location.hash !== nextHash) {
    window.history.replaceState(null, '', nextHash)
  }
}

const guideSteps = [
  {
    num: '1',
    title: 'Войти в систему',
    desc: 'Нажмите «Войти как admin» во вкладке «Игра» или зарегистрируйте игрока во вкладке «Доступ».'
  },
  {
    num: '2',
    title: 'Сыграть против бота',
    desc: 'Во вкладке «Игра» выберите сценарий и нажмите «Начать игру». Ходы идут по очереди с ботом.'
  },
  {
    num: '3',
    title: 'Управление кораблём',
    desc: 'В свой ход используйте кнопки или клавиши W (движение), R (поворот) и Space (выстрел).'
  },
  {
    num: '4',
    title: 'Смотреть живые матчи',
    desc: 'Во вкладке «Матчи» запускайте автономные бои 2v2 и подключайтесь как зритель.'
  },
  {
    num: '5',
    title: 'Разобрать реплей',
    desc: 'Во вкладке «Реплеи» прокручивайте ходы и создавайте ветвления «Что если».'
  }
]

const activeTab = ref<TabId>(parseTabFromHash())
const showGuide = ref(false)
const replayTargetGameId = ref<string | null>(null)
const matchesTargetGameId = ref<string | null>(null)

const session = useSession()
const { theme, toggleTheme } = useTheme()

const node1Online = ref(false)
const node2Online = ref(false)
const node1Name = ref('node-1')
const node2Name = ref('node-2')
const statusScopeVersion = ref<number | null>(null)
const statusActiveGames = ref(0)
const statusErrors = ref(0)
const statusMsgRate = ref(0)
let lastStatusMessages: number | null = null
let lastStatusTime: number | null = null
let statusTimer: number | undefined

function stripProtocol(url: string): string {
  return url.replace(/^https?:\/\//i, '')
}

async function pollClusterFooter(): Promise<void> {
  if (typeof document !== 'undefined' && document.hidden) {
    return
  }
  const [n1, n2, m] = await Promise.all([
    getClusterState(session.state.activeNodeUrl, session.state.token).catch(() => null),
    getHealth(session.state.secondaryNodeUrl).catch(() => null),
    getMetrics(session.state.activeNodeUrl).catch(() => null)
  ])
  node1Online.value = Boolean(n1)
  node2Online.value = Boolean(n2)
  if (n1) {
    node1Name.value = n1.node_name || 'node-1'
    statusScopeVersion.value = n1.scope_version
  } else {
    statusScopeVersion.value = null
  }
  if (m) {
    const now = Date.now()
    if (lastStatusMessages !== null && lastStatusTime !== null && now > lastStatusTime) {
      const dt = (now - lastStatusTime) / 1000
      statusMsgRate.value = Math.max(0, (m.spacebattle_messages_total - lastStatusMessages) / dt)
    }
    lastStatusMessages = m.spacebattle_messages_total
    lastStatusTime = now
    statusActiveGames.value = m.spacebattle_active_games
    statusErrors.value = m.spacebattle_errors_total
  } else {
    statusMsgRate.value = 0
  }
}

function roleLabel(role: UserRole | null): string {
  if (role === 'Admin') return 'Администратор'
  if (role === 'Player') return 'Игрок'
  if (role === 'Spectator') return 'Зритель'
  return ''
}

function selectTab(tab: TabId): void {
  activeTab.value = tab
  writeTabHash(tab)
}

function focusTab(index: number): void {
  const normalized = (index + tabs.length) % tabs.length
  const next = tabs[normalized]
  selectTab(next.id)
  const el = document.getElementById(`tab-${next.id}`)
  el?.focus()
}

function onTabKeydown(event: KeyboardEvent, index: number): void {
  if (event.key === 'ArrowRight') {
    event.preventDefault()
    focusTab(index + 1)
  } else if (event.key === 'ArrowLeft') {
    event.preventDefault()
    focusTab(index - 1)
  } else if (event.key === 'Home') {
    event.preventDefault()
    focusTab(0)
  } else if (event.key === 'End') {
    event.preventDefault()
    focusTab(tabs.length - 1)
  }
}

function handleOpenReplay(gameId: string): void {
  replayTargetGameId.value = gameId
  selectTab('replays')
}

function handleOpenMatches(gameId: string): void {
  matchesTargetGameId.value = gameId
  selectTab('matches')
}

function handleHashChange(): void {
  activeTab.value = parseTabFromHash()
}

onMounted(() => {
  writeTabHash(activeTab.value)
  window.addEventListener('hashchange', handleHashChange)
  void pollClusterFooter()
  statusTimer = window.setInterval(() => {
    void pollClusterFooter()
  }, 5000)
})

onBeforeUnmount(() => {
  window.removeEventListener('hashchange', handleHashChange)
  if (statusTimer !== undefined) {
    window.clearInterval(statusTimer)
    statusTimer = undefined
  }
})
</script>

<template>
  <div class="app-frame">
    <header class="app-topbar">
      <div class="app-topbar-inner">
        <div class="topbar-left">
          <h1 class="brand">
            <span class="brand-mark" aria-hidden="true" />
            SpaceBattle
          </h1>

          <nav class="tablist" role="tablist" aria-label="Разделы панели">
            <button
              v-for="(tab, index) in tabs"
              :id="`tab-${tab.id}`"
              :key="tab.id"
              type="button"
              role="tab"
              class="tab-btn"
              :aria-selected="activeTab === tab.id"
              :aria-controls="`panel-${tab.id}`"
              :tabindex="activeTab === tab.id ? 0 : -1"
              @click="selectTab(tab.id)"
              @keydown="onTabKeydown($event, index)"
            >
              {{ tab.label }}
            </button>
          </nav>
        </div>

        <div class="header-meta">
          <button type="button" class="shell-btn" @click="showGuide = !showGuide">
            Как играть
          </button>
          <button
            type="button"
            class="shell-btn"
            :aria-label="theme === 'light' ? 'Переключить на тёмную тему' : 'Переключить на светлую тему'"
            @click="toggleTheme"
          >
            {{ theme === 'light' ? 'Тёмная тема' : 'Светлая тема' }}
          </button>
          <template v-if="session.isAuthenticated.value">
            <span class="header-user">
              <span>{{ session.state.username }}</span>
              <span v-if="session.state.role === 'Admin'" class="shell-role">Администратор</span>
              <span v-else-if="roleLabel(session.state.role)" style="color: var(--shell-muted); font-size: 12px">
                {{ roleLabel(session.state.role) }}
              </span>
            </span>
            <button type="button" class="shell-btn" @click="session.logout">
              Выйти
            </button>
          </template>
          <span v-else style="color: var(--shell-muted); padding: 0 4px">Гость</span>
        </div>
      </div>
    </header>

    <main class="app-main">
      <section v-if="showGuide" class="guide-drawer" aria-label="Как играть">
        <div class="row-between">
          <h2>Как играть</h2>
          <button type="button" class="sm ghost" @click="showGuide = false">Закрыть</button>
        </div>
        <div class="guide-steps">
          <div v-for="item in guideSteps" :key="item.num" class="guide-step">
            <span class="guide-step-num">{{ item.num }}</span>
            <span class="guide-step-title">{{ item.title }}</span>
            <span class="guide-step-desc">{{ item.desc }}</span>
          </div>
        </div>
      </section>

      <div v-show="activeTab === 'play'" id="panel-play" role="tabpanel" aria-labelledby="tab-play">
        <PlayTab :active="activeTab === 'play'" @open-replay="handleOpenReplay" />
      </div>
      <div
        v-show="activeTab === 'matches'"
        id="panel-matches"
        role="tabpanel"
        aria-labelledby="tab-matches"
      >
        <MatchesTab :focus-game-id="matchesTargetGameId" @open-replay="handleOpenReplay" />
      </div>
      <div
        v-show="activeTab === 'replays'"
        id="panel-replays"
        role="tabpanel"
        aria-labelledby="tab-replays"
      >
        <ReplayTab :initial-game-id="replayTargetGameId" @open-arena="handleOpenMatches" />
      </div>
      <div
        v-show="activeTab === 'cluster'"
        id="panel-cluster"
        role="tabpanel"
        aria-labelledby="tab-cluster"
      >
        <ClusterTab :active="activeTab === 'cluster'" />
      </div>
      <div
        v-show="activeTab === 'metrics'"
        id="panel-metrics"
        role="tabpanel"
        aria-labelledby="tab-metrics"
      >
        <MetricsTab :active="activeTab === 'metrics'" />
      </div>
      <div v-show="activeTab === 'admin'" id="panel-admin" role="tabpanel" aria-labelledby="tab-admin">
        <AdminTab />
      </div>
    </main>

    <footer class="app-statusbar mono">
      <div class="app-statusbar-inner">
        <div class="status-group">
          <span :class="{ 'status-ok': node1Online }">
            {{ node1Name }} {{ stripProtocol(session.state.activeNodeUrl) }}
          </span>
          <span :class="{ 'status-ok': node2Online }">
            {{ node2Name }} {{ stripProtocol(session.state.secondaryNodeUrl) }}
          </span>
          <span v-if="statusScopeVersion !== null">GameBaseScope_v{{ statusScopeVersion }}</span>
        </div>
        <div class="status-group">
          <template v-if="node1Online">
            <span>{{ statusMsgRate.toFixed(1) }} msg/s</span>
            <span>матчей {{ statusActiveGames }}</span>
            <span>ошибок {{ statusErrors }}</span>
          </template>
          <span v-else>Сервер не отвечает</span>
        </div>
      </div>
    </footer>
  </div>
</template>
