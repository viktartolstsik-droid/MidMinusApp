import { useState } from 'react'
import LatestReadings from './LatestReadings.tsx'
import { metricLabel, metricUnit } from './labels.ts'
import { readingPlaces, readingTypes, type ReadingFilters } from './readingFilters.ts'
import { LocationSummary, TypeSummary } from './SummaryTables.tsx'
import TimeChart from './TimeChart.tsx'
import { useReadingRange } from './useReadingRange.ts'

export default function App() {
  const interval = useReadingRange()
  const [location, setLocation] = useState('')
  const [type, setType] = useState('')
  const filters: ReadingFilters = { location, type }

  return (
    <main>
      <div className="page-top">
        <header className="page-head">
          <h1>Readings</h1>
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
