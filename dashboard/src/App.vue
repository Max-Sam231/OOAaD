<script setup lang="ts">
import { ref } from 'vue'
import { useSession } from './composables/useSession'
import { useTheme } from './composables/useTheme'
import type { UserRole } from './types/api'
import ArenaTab from './components/ArenaTab.vue'
import ReplayTab from './components/ReplayTab.vue'
import ClusterTab from './components/ClusterTab.vue'
import MetricsTab from './components/MetricsTab.vue'
import AdminTab from './components/AdminTab.vue'

type TabId = 'arena' | 'replays' | 'cluster' | 'metrics' | 'admin'

const tabs: { id: TabId; label: string }[] = [
  { id: 'arena', label: 'Арена' },
  { id: 'replays', label: 'Реплеи' },
  { id: 'cluster', label: 'Кластер' },
  { id: 'metrics', label: 'Метрики' },
  { id: 'admin', label: 'Администрирование' }
]

const guideSteps = [
  {
    num: '01',
    title: 'Запустить кластер',
    desc: 'Выполните ./scripts/start-cluster.sh и убедитесь во вкладке «Кластер», что node-1 онлайн.'
  },
  {
    num: '02',
    title: 'Выполнить вход',
    desc: 'Войдите во вкладке «Администрирование» (admin / admin123) или зарегистрируйте игрока.'
  },
  {
    num: '03',
    title: 'Создать матч',
    desc: 'Во вкладке «Арена» выберите готовый JSON-сценарий или русский DSL и нажмите «Создать и подключиться».'
  },
  {
    num: '04',
    title: 'Управлять или наблюдать',
    desc: 'Выберите режим «Игрок» (Движение / Поворот / Выстрел) или «Зритель» для живого наблюдения.'
  },
  {
    num: '05',
    title: 'Открыть реплей',
    desc: 'Во вкладке «Реплеи» загрузите матч или демо-матч и при желании сделайте ветвление «Что если...».'
  }
]

const activeTab = ref<TabId>('arena')
const showGuide = ref(false)
const replayTargetGameId = ref<string | null>(null)
const arenaTargetGameId = ref<string | null>(null)

const session = useSession()
const { theme, toggleTheme } = useTheme()

function roleLabel(role: UserRole | null): string {
  if (role === 'Admin') return 'Администратор'
  if (role === 'Player') return 'Игрок'
  if (role === 'Spectator') return 'Зритель'
  return ''
}

function focusTab(index: number): void {
  const normalized = (index + tabs.length) % tabs.length
  const next = tabs[normalized]
  activeTab.value = next.id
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
  activeTab.value = 'replays'
}

function handleOpenArena(gameId: string): void {
  arenaTargetGameId.value = gameId
  activeTab.value = 'arena'
}
</script>

<template>
  <div class="app-shell">
    <header class="app-header">
      <div class="brand-block">
        <h1>SpaceBattle</h1>
        <div class="header-subtitle mono">
          {{ session.state.activeNodeUrl }} · резерв {{ session.state.secondaryNodeUrl }}
        </div>
      </div>

      <div class="header-meta">
        <button type="button" class="sm" @click="showGuide = !showGuide">
          Как начать играть
        </button>
        <button
          type="button"
          class="sm"
          :aria-label="theme === 'light' ? 'Переключить на тёмную тему' : 'Переключить на светлую тему'"
          @click="toggleTheme"
        >
          {{ theme === 'light' ? 'Светлая' : 'Тёмная' }}
        </button>
        <span v-if="session.isAuthenticated.value" class="badge ok">
          {{ session.state.username }} · {{ roleLabel(session.state.role) }}
        </span>
        <span v-else class="badge warn">Гость</span>
        <button v-if="session.isAuthenticated.value" type="button" class="sm" @click="session.logout">
          Выйти
        </button>
      </div>
    </header>

    <section v-if="showGuide" class="guide-drawer" aria-label="Как начать играть">
      <div class="row-between">
        <h2 style="margin: 0; font-size: 14px">Как начать играть</h2>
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
        @click="activeTab = tab.id"
        @keydown="onTabKeydown($event, index)"
      >
        {{ tab.label }}
      </button>
    </nav>

    <main>
      <div v-show="activeTab === 'arena'" id="panel-arena" role="tabpanel" aria-labelledby="tab-arena">
        <ArenaTab
          :focus-game-id="arenaTargetGameId"
          @open-replay="handleOpenReplay"
          @open-guide="showGuide = true"
        />
      </div>
      <div
        v-show="activeTab === 'replays'"
        id="panel-replays"
        role="tabpanel"
        aria-labelledby="tab-replays"
      >
        <ReplayTab :initial-game-id="replayTargetGameId" @open-arena="handleOpenArena" />
      </div>
      <div
        v-show="activeTab === 'cluster'"
        id="panel-cluster"
        role="tabpanel"
        aria-labelledby="tab-cluster"
      >
        <ClusterTab />
      </div>
      <div
        v-show="activeTab === 'metrics'"
        id="panel-metrics"
        role="tabpanel"
        aria-labelledby="tab-metrics"
      >
        <MetricsTab />
      </div>
      <div v-show="activeTab === 'admin'" id="panel-admin" role="tabpanel" aria-labelledby="tab-admin">
        <AdminTab />
      </div>
    </main>
  </div>
</template>
