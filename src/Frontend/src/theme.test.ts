import { describe, expect, it } from 'vitest'
import { oppositeTheme, parseTheme, resolveTheme, themeToggleLabel } from './theme.ts'

describe('theme', () => {
  it('keeps a stored light or dark choice', () => {
    expect(parseTheme('dark')).toBe('dark')
    expect(resolveTheme('light', true)).toBe('light')
  })

  it('falls back to the system preference', () => {
    expect(parseTheme('sepia')).toBeNull()
    expect(resolveTheme(null, true)).toBe('dark')
    expect(resolveTheme('', false)).toBe('light')
  })

  it('names the theme the button will switch to', () => {
    expect(oppositeTheme('light')).toBe('dark')
    expect(themeToggleLabel('dark')).toBe('Light theme')
    expect(themeToggleLabel('light')).toBe('Dark theme')
  })
})
