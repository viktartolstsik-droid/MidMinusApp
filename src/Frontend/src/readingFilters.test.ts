import { describe, expect, it } from 'vitest'
import { optionalFilter, readingWhere } from './readingFilters.ts'

describe('readingWhere', () => {
  it('sends no condition when both filters are empty', () => {
    expect(readingWhere({ location: '  ', type: '' })).toBeNull()
  })

  it('sends only the filled field', () => {
    expect(readingWhere({ location: ' Bedroom ', type: '' })).toEqual({
      location: { eq: 'Bedroom' },
    })
    expect(readingWhere({ location: '', type: 'energy' })).toEqual({
      type: { eq: 'energy' },
    })
  })

  it('sends place and type together', () => {
    expect(readingWhere({ location: 'Bedroom', type: 'air_quality.co2' })).toEqual({
      location: { eq: 'Bedroom' },
      type: { eq: 'air_quality.co2' },
    })
  })
})

describe('optionalFilter', () => {
  it('turns a blank place into an omitted argument', () => {
    expect(optionalFilter('  ')).toBeNull()
    expect(optionalFilter('Kitchen')).toBe('Kitchen')
  })
})
