const metricLabels: Record<string, string> = {
  energy: 'Energy',
  motion: 'Motion',
  'air_quality.co2': 'CO₂',
  'air_quality.pm25': 'PM2.5',
  'air_quality.humidity': 'Humidity',
}

const metricUnits: Record<string, string> = {
  'air_quality.co2': 'ppm',
  'air_quality.pm25': 'µg/m³',
  'air_quality.humidity': '%',
}

const numberFormat = new Intl.NumberFormat('en-US', { maximumFractionDigits: 3 })
const timeFormat = new Intl.DateTimeFormat('en-GB', {
  day: 'numeric',
  month: 'short',
  year: 'numeric',
  hour: '2-digit',
  minute: '2-digit',
  timeZone: 'UTC',
  hourCycle: 'h23',
})

export function metricLabel(type: string): string {
  return metricLabels[type] ?? type
}

export function metricUnit(type: string): string | null {
  return metricUnits[type] ?? null
}

export function seriesLabel(key: string): string {
  const separator = key.indexOf(' · ')
  if (separator < 0) {
    return key
  }
  const type = key.slice(separator + 3)
  return `${key.slice(0, separator)} · ${metricLabel(type)}`
}

export function formatNumber(value: number): string {
  return numberFormat.format(value)
}

export function formatMotion(value: number): string {
  return value >= 0.5 ? 'Detected' : 'Still'
}

export function formatUtc(value: string): string {
  return `${timeFormat.format(new Date(value))} UTC`
}
