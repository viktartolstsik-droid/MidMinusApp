import { describe, expect, it } from 'vitest'
import { formatMotion, metricLabel, metricUnit, seriesLabel } from './labels.ts'

describe('metric labels', () => {
  it('turns stored type names into words', () => {
    expect(metricLabel('air_quality.co2')).toBe('CO₂')
    expect(metricLabel('air_quality.humidity')).toBe('Humidity')
    expect(metricLabel('energy')).toBe('Energy')
  })

  it('keeps an unknown type as stored', () => {
    expect(metricLabel('custom')).toBe('custom')
  })

  it('renames only the type part of a chart series', () => {
    expect(seriesLabel('Bedroom · air_quality.pm25')).toBe('Bedroom · PM2.5')
    expect(seriesLabel('Bedroom · energy')).toBe('Bedroom · Energy')
  })

  it('adds a unit only where the source kind is known', () => {
    expect(metricUnit('air_quality.co2')).toBe('ppm')
    expect(metricUnit('air_quality.humidity')).toBe('%')
    expect(metricUnit('energy')).toBeNull()
    expect(metricUnit('motion')).toBeNull()
  })

  it('reads motion as a state', () => {
    expect(formatMotion(1)).toBe('Detected')
    expect(formatMotion(0)).toBe('Still')
  })
})
