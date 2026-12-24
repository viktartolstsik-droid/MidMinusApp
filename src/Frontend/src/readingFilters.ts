export const readingPlaces = [
  'Kitchen',
  'Living Room',
  'Bedroom',
  'Garage',
  'Office',
  'Corridor',
] as const

export const readingTypes = [
  'energy',
  'motion',
  'air_quality.co2',
  'air_quality.pm25',
  'air_quality.humidity',
] as const

export type ReadingFilters = {
  location: string
  type: string
}

export type ReadingWhere = {
  location?: { eq: string }
  type?: { eq: string }
}

export function optionalFilter(value: string): string | null {
  const trimmed = value.trim()
  return trimmed === '' ? null : trimmed
}

export function readingWhere(filters: ReadingFilters): ReadingWhere | null {
  const where: ReadingWhere = {}
  const location = optionalFilter(filters.location)
  if (location) {
    where.location = { eq: location }
  }
  if (filters.type) {
    where.type = { eq: filters.type }
  }
  return where.location || where.type ? where : null
}
