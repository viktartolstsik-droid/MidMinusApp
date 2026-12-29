import { useApolloClient } from '@apollo/client/react'
import { lazy, Suspense, useEffect, useMemo, useState } from 'react'
import { BrandMark } from './BrandMark.tsx'
import { ChartBoundary } from './ChartBoundary.tsx'
import LatestReadings from './LatestReadings.tsx'
import { ThemeIcon } from './ThemeIcon.tsx'
import { dashboardTabs, nextTab, tabFromDigit, tabHint } from './dashboardTabs.ts'
import { debounce, liveStatusText } from './liveChannel.ts'
import { metricLabel, metricUnit } from './labels.ts'
import { readingPlaces, readingTypes, type ReadingFilters } from './readingFilters.ts'
import { Select, type SelectOption } from './Select.tsx'
import { LocationSummary, TypeSummary } from './SummaryTables.tsx'
import { themeToggleLabel } from './theme.ts'
import { useDashboardTab } from './useDashboardTab.ts'
import { useLiveChannel } from './useLiveChannel.ts'
import { useReadingRange } from './useReadingRange.ts'
import { useTheme } from './useTheme.ts'

// The chart library is the heaviest part of the page, so it loads only for the Charts tab.
const loadTimeChart = () => import('./TimeChart.tsx')
const TimeChart = lazy(loadTimeChart)

function preloadCharts() {
  // A failed preload is reported by ChartBoundary once the tab is opened.
  loadTimeChart().catch(() => undefined)
}

const locationOptions: SelectOption[] = [
  { value: '', label: 'All' },
  ...readingPlaces.map((place) => ({ value: place, label: place })),
]

const typeOptions: SelectOption[] = [
  { value: '', label: 'All' },
  ...readingTypes.map((item) => {
    const unit = metricUnit(item)
    return { value: item, label: unit ? `${metricLabel(item)} ${unit}` : metricLabel(item) }
  }),
]

export default function App() {
  const client = useApolloClient()
  const interval = useReadingRange()
  const { theme, toggleTheme } = useTheme()
  const [tab, setTab] = useDashboardTab()
  const [location, setLocation] = useState('')
  const [type, setType] = useState('')
  const filters: ReadingFilters = { location, type }
  const refresh = useMemo(
    () =>
      debounce(() => {
        void client.refetchQueries({ include: 'active' })
      }, 300),
    [client],
  )
  const live = useLiveChannel(() => {
    refresh()
  })

  useEffect(() => () => refresh.cancel(), [refresh])

  useEffect(() => {
    const onKey = (event: KeyboardEvent) => {
      const target = event.target
      if (
        target instanceof HTMLElement &&
        (target.tagName === 'INPUT' || target.tagName === 'SELECT' || target.tagName === 'TEXTAREA')
      ) {
        return
      }
      const digitTab = tabFromDigit(event.key)
      if (digitTab) {
        setTab(digitTab)
        return
      }
      if (event.key === 'ArrowRight') {
        setTab(nextTab(tab, 1))
      }
      if (event.key === 'ArrowLeft') {
        setTab(nextTab(tab, -1))
      }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [setTab, tab])


  return (
    <main>
      <header className="topbar">
        <div className="brand">
          <BrandMark />
          <h1>Readings</h1>
        </div>
        <div className="topbar-actions">
          <p
            className={
              live === 'live'
                ? 'live-status'
                : live === 'connecting'
                  ? 'live-status is-wait'
                  : 'live-status is-down'
            }
            role="status"
          >
            <span className="live-dot" aria-hidden="true" />
            {liveStatusText(live)}
          </p>
          <button
            className="theme-toggle"
            type="button"
            onClick={toggleTheme}
            aria-label={themeToggleLabel(theme)}
            title={themeToggleLabel(theme)}
          >
            <ThemeIcon theme={theme} />
          </button>
        </div>
      </header>

      <div className="toolbar">
        <div className="tabs" role="tablist" aria-label="Dashboard sections">
          {dashboardTabs.map((item) => (
            <button
              key={item.id}
              type="button"
              role="tab"
              id={`tab-${item.id}`}
              aria-selected={tab === item.id}
              aria-controls={`panel-${item.id}`}
              className={tab === item.id ? 'tab is-active' : 'tab'}
              onClick={() => setTab(item.id)}
              onPointerEnter={item.id === 'charts' ? preloadCharts : undefined}
              onFocus={item.id === 'charts' ? preloadCharts : undefined}
            >
              {item.label}
            </button>
          ))}
        </div>
        <div className="filters">
          <Select
            label="Location"
            value={location}
            options={locationOptions}
            onChange={setLocation}
          />
          <Select label="Type" value={type} options={typeOptions} onChange={setType} />
        </div>
      </div>

      <div className="tab-stage" key={tab}>
        <p className="lead">{tabHint(tab)}</p>
        <div
          className="tab-panel"
          role="tabpanel"
          id={`panel-${tab}`}
          aria-labelledby={`tab-${tab}`}
        >
          {tab === 'rooms' ? <LatestReadings filters={filters} /> : null}
          {tab === 'charts' ? (
            <ChartBoundary>
              <Suspense
                fallback={
                  <section aria-busy="true">
                    <h2>Through the day</h2>
                    <p className="status">Loading</p>
                  </section>
                }
              >
                <TimeChart interval={interval} filters={filters} />
              </Suspense>
            </ChartBoundary>
          ) : null}
          {tab === 'summaries' ? (
            <div className="summary-grid">
              <LocationSummary interval={interval} filters={filters} />
              <TypeSummary interval={interval} filters={filters} />
            </div>
          ) : null}
        </div>
      </div>
    </main>
  )
}
