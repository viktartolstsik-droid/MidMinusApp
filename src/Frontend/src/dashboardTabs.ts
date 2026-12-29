export const dashboardTabs = [
  { id: 'rooms', label: 'Rooms', hint: 'Latest value in each room' },
  { id: 'charts', label: 'Charts', hint: 'How values moved through the chosen day' },
  { id: 'summaries', label: 'Summaries', hint: 'Averages by location and by type' },
] as const

export type DashboardTab = (typeof dashboardTabs)[number]['id']

export const tabStorageKey = 'midminus-tab'

export function parseTab(value: string | null | undefined): DashboardTab {
  return dashboardTabs.some((tab) => tab.id === value) ? (value as DashboardTab) : 'rooms'
}

export function tabFromDigit(key: string): DashboardTab | null {
  if (key === '1') {
    return 'rooms'
  }
  if (key === '2') {
    return 'charts'
  }
  if (key === '3') {
    return 'summaries'
  }
  return null
}

export function nextTab(current: DashboardTab, step: 1 | -1): DashboardTab {
  const index = dashboardTabs.findIndex((tab) => tab.id === current)
  const next = (index + step + dashboardTabs.length) % dashboardTabs.length
  return dashboardTabs[next].id
}

export function tabHint(id: DashboardTab): string {
  return dashboardTabs.find((tab) => tab.id === id)?.hint ?? dashboardTabs[0].hint
}
