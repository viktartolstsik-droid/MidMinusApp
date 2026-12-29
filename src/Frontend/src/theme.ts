export type ThemeName = 'light' | 'dark'

export const themeStorageKey = 'midminus-theme'

export function parseTheme(value: string | null | undefined): ThemeName | null {
  return value === 'light' || value === 'dark' ? value : null
}

export function resolveTheme(stored: string | null | undefined, prefersDark: boolean): ThemeName {
  return parseTheme(stored) ?? (prefersDark ? 'dark' : 'light')
}

export function oppositeTheme(theme: ThemeName): ThemeName {
  return theme === 'dark' ? 'light' : 'dark'
}

export function themeToggleLabel(theme: ThemeName): string {
  return theme === 'dark' ? 'Light theme' : 'Dark theme'
}
