import { useApolloClient } from '@apollo/client/react'
import { useEffect, useMemo, useState } from 'react'
import LatestReadings from './LatestReadings.tsx'
import { debounce, liveStatusText } from './liveChannel.ts'
import { metricLabel, metricUnit } from './labels.ts'
import { readingPlaces, readingTypes, type ReadingFilters } from './readingFilters.ts'
import { LocationSummary, TypeSummary } from './SummaryTables.tsx'
import TimeChart from './TimeChart.tsx'
import { useLiveChannel } from './useLiveChannel.ts'
import { useReadingRange } from './useReadingRange.ts'

export default function App() {
  const client = useApolloClient()
  const interval = useReadingRange()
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
  const live = useLiveChannel(refresh)

  useEffect(() => () => refresh.cancel(), [refresh])

  return (
    <main>
      <div className="page-top">
        <header className="page-head">
          <h1>Readings</h1>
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
            {liveStatusText(live)}
          </p>
        </header>
        <div className="filters">
          <label>
            Location
            <select value={location} onChange={(event) => setLocation(event.target.value)}>
              <option value="">All</option>
              {readingPlaces.map((place) => (
                <option key={place} value={place}>
                  {place}
                </option>
              ))}
            </select>
          </label>
          <label>
            Type
            <select value={type} onChange={(event) => setType(event.target.value)}>
              <option value="">All</option>
              {readingTypes.map((item) => (
                <option key={item} value={item}>
                  {metricUnit(item) ? `${metricLabel(item)} ${metricUnit(item)}` : metricLabel(item)}
                </option>
              ))}
            </select>
          </label>
        </div>
      </div>
      <p className="lead">
        The cards are the latest value in each room. The charts show how that value moved through the chosen day.
      </p>
      <div className="panels">
        <LatestReadings filters={filters} />
        <TimeChart interval={interval} filters={filters} />
        <LocationSummary interval={interval} filters={filters} />
        <TypeSummary interval={interval} filters={filters} />
      </div>
    </main>
  )
}
