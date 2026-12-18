import { metricLabel, metricUnit } from './labels.ts'

export function MetricName({ type }: { type: string }) {
  const unit = metricUnit(type)
  return (
    <>
      {metricLabel(type)}
      {unit ? <span className="metric-unit">{unit}</span> : null}
    </>
  )
}

export function SeriesName({ seriesKey }: { seriesKey: string }) {
  const separator = seriesKey.indexOf(' · ')
  if (separator < 0) {
    return seriesKey
  }
  return (
    <>
      {seriesKey.slice(0, separator)} · {metricLabel(seriesKey.slice(separator + 3))}
    </>
  )
}
