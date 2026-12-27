<script setup lang="ts">
import { onMounted, ref, watch } from 'vue'
import { createAdmin, getClusterState, hotReloadPlugins, listUsers, loginUser, registerUser } from '../api/client'
import { useSession } from '../composables/useSession'
import type { UserRole, UserSummaryDto } from '../types/api'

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

function roleLabel(role: UserRole): string {
  if (role === 'Admin') return 'Администратор'
  if (role === 'Player') return 'Игрок'
  return 'Зритель'
}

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
    const loadedUsers = await listUsers(session.state.activeNodeUrl, session.state.token)
    users.value = loadedUsers
    for (const user of loadedUsers) {
      session.rememberUserName(user.user_id, user.username)
    }
  } catch (err) {
    notice.value = {
      kind: 'error',
      text: err instanceof Error ? err.message : 'Не удалось загрузить пользователей'
    }
  }
}

async function handleLogin(): Promise<void> {
  notice.value = null
  try {
    const auth = await loginUser(session.state.activeNodeUrl, loginUsername.value, loginPassword.value)
    session.setAuth(auth)
    notice.value = {
      kind: 'success',
      text: `Выполнен вход: ${auth.username} (${roleLabel(auth.role)}).`
    }
    await refreshAdminData()
  } catch (err) {
    notice.value = { kind: 'error', text: err instanceof Error ? err.message : 'Ошибка входа' }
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
    notice.value = {
      kind: 'success',
      text: `Зарегистрирован пользователь ${auth.username} (${roleLabel(auth.role)}).`
    }
    await refreshAdminData()
  } catch (err) {
    notice.value = { kind: 'error', text: err instanceof Error ? err.message : 'Ошибка регистрации' }
  }
}

async function handleCreateAdmin(): Promise<void> {
  if (!session.state.token) {
    notice.value = { kind: 'error', text: 'Требуется токен администратора.' }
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
    notice.value = { kind: 'success', text: `Администратор ${auth.username} создан или повышен.` }
    newAdminUsername.value = ''
    newAdminPassword.value = ''
    await refreshAdminData()
  } catch (err) {
    notice.value = {
      kind: 'error',
      text: err instanceof Error ? err.message : 'Не удалось создать администратора'
    }
  }
}

async function handleHotReload(): Promise<void> {
  if (!session.state.token) {
    notice.value = { kind: 'error', text: 'Требуется токен администратора.' }
    return
  }
  const dir = pluginsDir.value.trim()
  if (!dir) {
    notice.value = { kind: 'error', text: 'Укажите каталог плагинов.' }
    return
  }
  notice.value = null
  try {
    await hotReloadPlugins(session.state.activeNodeUrl, dir, session.state.token)
    await refreshAdminData()
    notice.value = {
      kind: 'success',
      text: `Плагины перезагружены. Активный scope: GameBaseScope_v${scopeVersion.value ?? '?'}`
    }
  } catch (err) {
    notice.value = {
      kind: 'error',
      text: err instanceof Error ? err.message : 'Ошибка горячей перезагрузки'
    }
  }
}

watch(
  () => [session.state.token, session.state.role, session.state.activeNodeUrl],
  () => {
    void refreshAdminData()
  }
)

onMounted(() => {
  void refreshAdminData()
})
</script>

<template>
  <div class="stack">
    <div v-if="notice" class="notice" :class="notice.kind">{{ notice.text }}</div>

    <div class="grid-2">
      <section class="panel stack">
        <h2>Вход</h2>
        <div class="field">
          <label for="login-user">Имя пользователя</label>
          <input id="login-user" v-model="loginUsername" autocomplete="username" />
        </div>
        <div class="field">
          <label for="login-pass">Пароль</label>
          <input id="login-pass" v-model="loginPassword" type="password" autocomplete="current-password" />
        </div>
        <div class="row">
          <button type="button" :class="{ primary: !session.isAuthenticated.value }" @click="handleLogin">
            Войти
          </button>
          <button
            v-if="session.isAuthenticated.value"
            type="button"
            @click="session.logout(); refreshAdminData()"
          >
            Выйти
          </button>
        </div>
      </section>

      <section class="panel stack">
        <h2>Регистрация</h2>
        <div class="field">
          <label for="reg-user">Имя пользователя</label>
          <input id="reg-user" v-model="registerUsername" />
        </div>
        <div class="field">
          <label for="reg-pass">Пароль</label>
          <input id="reg-pass" v-model="registerPassword" type="password" />
        </div>
        <div class="field">
          <label for="reg-role">Роль</label>
          <select id="reg-role" v-model="registerRole">
            <option value="Player">Игрок</option>
            <option value="Spectator">Зритель</option>
          </select>
        </div>
        <button type="button" @click="handleRegister">Создать аккаунт</button>
      </section>
    </div>

    <div class="grid-2">
      <section class="panel stack">
        <h2>Создать или повысить администратора</h2>
        <div class="field">
          <label for="adm-user">Имя администратора</label>
          <input id="adm-user" v-model="newAdminUsername" />
        </div>
        <div class="field">
          <label for="adm-pass">Пароль</label>
          <input id="adm-pass" v-model="newAdminPassword" type="password" />
        </div>
        <button type="button" :disabled="!session.isAdmin.value" @click="handleCreateAdmin">
          Назначить администратором
        </button>
      </section>

      <section class="panel stack">
        <div class="row-between">
          <h2>Перезагрузка плагинов</h2>
          <span v-if="scopeVersion !== null" class="muted mono" style="font-size: 12px">
            GameBaseScope_v{{ scopeVersion }}
          </span>
        </div>
        <div class="field">
          <label for="plugins-dir">Каталог плагинов</label>
          <input id="plugins-dir" v-model="pluginsDir" placeholder="./plugins" />
        </div>
        <button
          type="button"
          :class="{ primary: session.isAdmin.value }"
          :disabled="!session.isAdmin.value || !pluginsDir.trim()"
          @click="handleHotReload"
        >
          Перезагрузить плагины
        </button>
      </section>
    </div>

    <section class="panel stack">
      <div class="row-between">
        <h2>Пользователи ({{ users.length }})</h2>
        <button type="button" class="sm" @click="refreshAdminData">Обновить</button>
      </div>
      <div class="table-wrap">
        <table>
          <thead>
            <tr>
              <th>ID</th>
              <th>Имя</th>
              <th>Роль</th>
              <th>Создан (UTC)</th>
            </tr>
          </thead>
          <tbody>
            <tr v-if="users.length === 0">
              <td colspan="4" class="muted">
                {{ session.isAdmin.value ? 'Список пользователей пуст.' : 'Войдите как администратор, чтобы просмотреть список.' }}
              </td>
            </tr>
            <tr v-for="user in users" :key="user.user_id">
              <td class="mono">{{ user.user_id }}</td>
              <td>{{ user.username }}</td>
              <td>
                <span v-if="user.role === 'Admin'" class="badge ok">Администратор</span>
                <span v-else>{{ roleLabel(user.role) }}</span>
              </td>
              <td class="mono">{{ user.created_at_utc }}</td>
            </tr>
          </tbody>
        </table>
      </div>
    </section>
  </div>
</template>
