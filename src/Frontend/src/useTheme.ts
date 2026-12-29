import { useEffect, useState } from 'react'
import {
  oppositeTheme,
  parseTheme,
  resolveTheme,
  themeStorageKey,
  type ThemeName,
} from './theme.ts'

function readTheme(): ThemeName {
  const fromDom = parseTheme(document.documentElement.dataset.theme)
  if (fromDom) {
    return fromDom
  }
  let stored: string | null = null
  try {
    stored = localStorage.getItem(themeStorageKey)
  } catch {
    stored = null
  }
  return resolveTheme(stored, window.matchMedia('(prefers-color-scheme: dark)').matches)
}

export function useTheme(): { theme: ThemeName; toggleTheme: () => void } {
  const [theme, setTheme] = useState<ThemeName>(readTheme)

  useEffect(() => {
    document.documentElement.dataset.theme = theme
    try {
      localStorage.setItem(themeStorageKey, theme)
    } catch {
      // Private mode can refuse storage; the open page still keeps the choice.
    }
  }, [theme])

  return {
    theme,
    toggleTheme: () => setTheme((current) => oppositeTheme(current)),
  }
}
