import { describe, expect, it } from 'vitest'
import { nextTheme, resolveInitialTheme } from '../composables/useTheme'

describe('useTheme helpers', () => {
  it('defaults to light theme when unset or unknown', () => {
    expect(resolveInitialTheme(null)).toBe('light')
    expect(resolveInitialTheme(undefined)).toBe('light')
    expect(resolveInitialTheme('')).toBe('light')
    expect(resolveInitialTheme('sepia')).toBe('light')
  })

  it('respects stored dark theme and toggles cleanly', () => {
    expect(resolveInitialTheme('dark')).toBe('dark')
    expect(resolveInitialTheme('light')).toBe('light')
    expect(nextTheme('light')).toBe('dark')
    expect(nextTheme('dark')).toBe('light')
  })
})
