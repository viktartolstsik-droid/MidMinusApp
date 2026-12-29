import { useEffect, useState } from 'react'
import { parseTab, tabStorageKey, type DashboardTab } from './dashboardTabs.ts'

function readTab(): DashboardTab {
  try {
    return parseTab(sessionStorage.getItem(tabStorageKey))
  } catch {
    return 'rooms'
  }
}

export function useDashboardTab(): [DashboardTab, (tab: DashboardTab) => void] {
  const [tab, setTab] = useState<DashboardTab>(readTab)

  useEffect(() => {
    try {
      sessionStorage.setItem(tabStorageKey, tab)
    } catch {
      // The open page still keeps the tab if storage is blocked.
    }
  }, [tab])

  return [tab, setTab]
}
