import { ref } from 'vue'

export type ThemeMode = 'light' | 'dark'

export const THEME_STORAGE_KEY = 'spacebattle.dashboard.theme.v1'

export function resolveInitialTheme(stored: string | null | undefined): ThemeMode {
  return stored === 'dark' ? 'dark' : 'light'
}

export function nextTheme(current: ThemeMode): ThemeMode {
  return current === 'light' ? 'dark' : 'light'
}

function readStoredTheme(): ThemeMode {
  try {
    if (typeof window === 'undefined' || !window.localStorage) {
      return 'light'
    }
    return resolveInitialTheme(window.localStorage.getItem(THEME_STORAGE_KEY))
  } catch {
    return 'light'
  }
}

function applyThemeToDocument(mode: ThemeMode): void {
  if (typeof document === 'undefined') {
    return
  }
  const root = document.documentElement
  root.setAttribute('data-theme', mode)
  root.style.colorScheme = mode
}

const theme = ref<ThemeMode>(readStoredTheme())
applyThemeToDocument(theme.value)

export function useTheme() {
  function setTheme(mode: ThemeMode): void {
    theme.value = mode
    applyThemeToDocument(mode)
    try {
      if (typeof window !== 'undefined' && window.localStorage) {
        window.localStorage.setItem(THEME_STORAGE_KEY, mode)
      }
    } catch {
      return
    }
  }

  function toggleTheme(): void {
    setTheme(nextTheme(theme.value))
  }

  return {
    theme,
    setTheme,
    toggleTheme
  }
}
