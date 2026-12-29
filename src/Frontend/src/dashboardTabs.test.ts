import { describe, expect, it } from 'vitest'
import { nextTab, parseTab, tabFromDigit, tabHint } from './dashboardTabs.ts'

describe('dashboard tabs', () => {
  it('opens rooms when the stored tab is missing or unknown', () => {
    expect(parseTab(null)).toBe('rooms')
    expect(parseTab('overview')).toBe('rooms')
    expect(parseTab('charts')).toBe('charts')
  })

  it('maps digit keys and wraps around the ends', () => {
    expect(tabFromDigit('2')).toBe('charts')
    expect(tabFromDigit('9')).toBeNull()
    expect(nextTab('rooms', -1)).toBe('summaries')
    expect(nextTab('summaries', 1)).toBe('rooms')
  })

  it('keeps a short hint for the open tab', () => {
    expect(tabHint('charts')).toBe('How values moved through the chosen day')
  })
})
