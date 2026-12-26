<script setup lang="ts">
import { ref } from 'vue'
import { useSession } from './composables/useSession'
import ArenaTab from './components/ArenaTab.vue'
import ClusterTab from './components/ClusterTab.vue'
import MetricsTab from './components/MetricsTab.vue'
import AdminTab from './components/AdminTab.vue'

type TabId = 'arena' | 'cluster' | 'metrics' | 'admin'

const tabs: { id: TabId; label: string }[] = [
  { id: 'arena', label: 'Arena' },
  { id: 'cluster', label: 'Cluster' },
  { id: 'metrics', label: 'Metrics' },
  { id: 'admin', label: 'Admin' }
]

const activeTab = ref<TabId>('arena')
const session = useSession()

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
</script>

<template>
  <div class="app-shell">
    <header class="app-header">
      <div>
        <h1>SpaceBattle Cluster Dashboard</h1>
        <div class="muted mono" style="font-size: 0.78rem">
          {{ session.state.activeNodeUrl }} · peer {{ session.state.secondaryNodeUrl }}
        </div>
      </div>

      <div class="header-meta">
        <span v-if="session.isAuthenticated.value" class="badge ok">
          {{ session.state.username }} ({{ session.state.role }})
        </span>
        <span v-else class="badge warn">Anonymous</span>
        <button v-if="session.isAuthenticated.value" type="button" @click="session.logout">
          Logout
        </button>
      </div>
    </header>

    <nav class="tablist" role="tablist" aria-label="Dashboard sections">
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
        <ArenaTab />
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
