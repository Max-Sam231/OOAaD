<script setup lang="ts">
import { ref } from 'vue'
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

const guideSteps = [
  {
    num: '01',
    title: 'Войти в систему',
    desc: 'Нажмите «Войти как admin» во вкладке «Игра» или зарегистрируйте игрока во вкладке «Доступ».'
  },
  {
    num: '02',
    title: 'Сыграть против бота',
    desc: 'Во вкладке «Игра» выберите пресет и нажмите «Начать игру». Ходы идут строго по очереди с ботом.'
  },
  {
    num: '03',
    title: 'Управление кораблём',
    desc: 'На ваш ход доступны кнопки и клавиши W (движение), R (поворот) и Space (выстрел).'
  },
  {
    num: '04',
    title: 'Смотреть живые матчи',
    desc: 'Во вкладке «Матчи» запускайте автономные бои 2v2 и подключайтесь к любому матчу как зритель.'
  },
  {
    num: '05',
    title: 'Разобрать реплей',
    desc: 'Во вкладке «Реплеи» прокручивайте ходы матча и создавайте ветвления «Что если...».'
  }
]

const activeTab = ref<TabId>('play')
const showGuide = ref(false)
const replayTargetGameId = ref<string | null>(null)
const matchesTargetGameId = ref<string | null>(null)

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

function handleOpenMatches(gameId: string): void {
  matchesTargetGameId.value = gameId
  activeTab.value = 'matches'
}
</script>

<template>
  <div class="app-shell">
    <header class="app-header">
      <h1>SpaceBattle</h1>

      <div class="header-meta">
        <button type="button" class="sm" @click="showGuide = !showGuide">
          Как играть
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

    <section v-if="showGuide" class="guide-drawer" aria-label="Как играть">
      <div class="row-between">
        <h2 style="margin: 0; font-size: 14px">Как играть</h2>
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
      <div v-show="activeTab === 'play'" id="panel-play" role="tabpanel" aria-labelledby="tab-play">
        <PlayTab @open-replay="handleOpenReplay" />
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
