<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { createAdmin, getClusterState, hotReloadPlugins, listUsers, loginUser, registerUser } from '../api/client'
import { useSession } from '../composables/useSession'
import type { UserSummaryDto } from '../types/api'

const session = useSession()

const loginUsername = ref('')
const loginPassword = ref('')
const registerUsername = ref('')
const registerPassword = ref('')
const registerRole = ref<'Player' | 'Spectator'>('Player')
const newAdminUsername = ref('')
const newAdminPassword = ref('')
const pluginsDir = ref('')
const scopeVersion = ref<number | null>(null)
const users = ref<UserSummaryDto[]>([])
const notice = ref<{ kind: 'error' | 'success'; text: string } | null>(null)

async function refreshAdminData(): Promise<void> {
  try {
    const state = await getClusterState(session.state.activeNodeUrl, session.state.token)
    scopeVersion.value = state.scope_version
  } catch {
    scopeVersion.value = null
  }
  if (!session.isAdmin.value || !session.state.token) {
    users.value = []
    return
  }
  try {
    users.value = await listUsers(session.state.activeNodeUrl, session.state.token)
  } catch (err) {
    notice.value = { kind: 'error', text: err instanceof Error ? err.message : 'Failed to load users' }
  }
}

async function handleLogin(): Promise<void> {
  notice.value = null
  try {
    const auth = await loginUser(session.state.activeNodeUrl, loginUsername.value, loginPassword.value)
    session.setAuth(auth)
    notice.value = { kind: 'success', text: `Signed in as ${auth.username} (${auth.role}).` }
    await refreshAdminData()
  } catch (err) {
    notice.value = { kind: 'error', text: err instanceof Error ? err.message : 'Login failed' }
  }
}

async function handleRegister(): Promise<void> {
  notice.value = null
  try {
    const auth = await registerUser(
      session.state.activeNodeUrl,
      registerUsername.value,
      registerPassword.value,
      registerRole.value
    )
    session.setAuth(auth)
    notice.value = { kind: 'success', text: `Registered ${auth.username} (${auth.role}).` }
    await refreshAdminData()
  } catch (err) {
    notice.value = { kind: 'error', text: err instanceof Error ? err.message : 'Registration failed' }
  }
}

async function handleCreateAdmin(): Promise<void> {
  if (!session.state.token) {
    notice.value = { kind: 'error', text: 'Admin token required.' }
    return
  }
  notice.value = null
  try {
    const auth = await createAdmin(
      session.state.activeNodeUrl,
      newAdminUsername.value,
      newAdminPassword.value,
      session.state.token
    )
    notice.value = { kind: 'success', text: `Created/promoted admin ${auth.username}.` }
    newAdminUsername.value = ''
    newAdminPassword.value = ''
    await refreshAdminData()
  } catch (err) {
    notice.value = { kind: 'error', text: err instanceof Error ? err.message : 'Create admin failed' }
  }
}

async function handleHotReload(): Promise<void> {
  if (!session.state.token) {
    notice.value = { kind: 'error', text: 'Admin token required.' }
    return
  }
  notice.value = null
  try {
    await hotReloadPlugins(session.state.activeNodeUrl, pluginsDir.value || undefined, session.state.token)
    await refreshAdminData()
    notice.value = {
      kind: 'success',
      text: `Plugins reloaded. Active scope: GameBaseScope_v${scopeVersion.value ?? '?'}`
    }
  } catch (err) {
    notice.value = { kind: 'error', text: err instanceof Error ? err.message : 'Hot reload failed' }
  }
}

onMounted(() => {
  refreshAdminData()
})
</script>

<template>
  <div class="stack">
    <div v-if="notice" class="notice" :class="notice.kind">{{ notice.text }}</div>

    <div class="grid-2">
      <section class="panel stack">
        <h2>Login</h2>
        <div class="field">
          <label for="login-user">Username</label>
          <input id="login-user" v-model="loginUsername" autocomplete="username" />
        </div>
        <div class="field">
          <label for="login-pass">Password</label>
          <input id="login-pass" v-model="loginPassword" type="password" autocomplete="current-password" />
        </div>
        <div class="row">
          <button type="button" class="primary" @click="handleLogin">Sign In</button>
          <button v-if="session.isAuthenticated.value" type="button" @click="session.logout(); refreshAdminData()">
            Logout
          </button>
        </div>
      </section>

      <section class="panel stack">
        <h2>Register</h2>
        <div class="field">
          <label for="reg-user">Username</label>
          <input id="reg-user" v-model="registerUsername" />
        </div>
        <div class="field">
          <label for="reg-pass">Password</label>
          <input id="reg-pass" v-model="registerPassword" type="password" />
        </div>
        <div class="field">
          <label for="reg-role">Role</label>
          <select id="reg-role" v-model="registerRole">
            <option value="Player">Player</option>
            <option value="Spectator">Spectator</option>
          </select>
        </div>
        <button type="button" class="primary" @click="handleRegister">Register Account</button>
      </section>
    </div>

    <div class="grid-2">
      <section class="panel stack">
        <h2>Create / Promote Admin</h2>
        <div class="field">
          <label for="adm-user">Admin Username</label>
          <input id="adm-user" v-model="newAdminUsername" />
        </div>
        <div class="field">
          <label for="adm-pass">Admin Password</label>
          <input id="adm-pass" v-model="newAdminPassword" type="password" />
        </div>
        <button type="button" class="primary" :disabled="!session.isAdmin.value" @click="handleCreateAdmin">
          Create Admin
        </button>
      </section>

      <section class="panel stack">
        <div class="row" style="justify-content: space-between">
          <h2 style="margin: 0">Plugin Hot-Reload</h2>
          <span v-if="scopeVersion !== null" class="badge ok mono">GameBaseScope_v{{ scopeVersion }}</span>
        </div>
        <div class="field">
          <label for="plugins-dir">Plugins Directory (optional)</label>
          <input id="plugins-dir" v-model="pluginsDir" placeholder="./plugins" />
        </div>
        <button type="button" class="primary" :disabled="!session.isAdmin.value" @click="handleHotReload">
          Reload Plugins
        </button>
      </section>
    </div>

    <section class="panel">
      <div class="row" style="justify-content: space-between; margin-bottom: 0.75rem">
        <h2 style="margin: 0">Users ({{ users.length }})</h2>
        <button type="button" @click="refreshAdminData">Refresh</button>
      </div>
      <div class="table-wrap">
        <table>
          <thead>
            <tr>
              <th>User ID</th>
              <th>Username</th>
              <th>Role</th>
              <th>Created (UTC)</th>
            </tr>
          </thead>
          <tbody>
            <tr v-if="users.length === 0">
              <td colspan="4" class="muted">Sign in as Admin to inspect users.</td>
            </tr>
            <tr v-for="user in users" :key="user.user_id">
              <td class="mono">{{ user.user_id }}</td>
              <td>{{ user.username }}</td>
              <td><span class="badge">{{ user.role }}</span></td>
              <td class="mono">{{ user.created_at_utc }}</td>
            </tr>
          </tbody>
        </table>
      </div>
    </section>
  </div>
</template>
