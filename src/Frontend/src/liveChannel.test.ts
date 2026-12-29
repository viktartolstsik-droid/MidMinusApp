import { afterEach, describe, expect, it, vi } from 'vitest'
import { debounce, liveLocation, liveStatusText } from './liveChannel.ts'

describe('live status text', () => {
  it('says when the channel is down', () => {
    expect(liveStatusText('offline')).toBe('Live updates unavailable')
    expect(liveStatusText('reconnecting')).toBe('Live updates reconnecting')
  })
})

describe('live location', () => {
  it('reads the room from a reading notice', () => {
    expect(liveLocation({ location: 'Kitchen', type: 'energy' })).toBe('Kitchen')
    expect(liveLocation({ Location: 'Office' })).toBe('Office')
  })

  it('ignores a notice without a room', () => {
    expect(liveLocation(null)).toBeNull()
    expect(liveLocation({ location: '  ' })).toBeNull()
    expect(liveLocation({ type: 'motion' })).toBeNull()
  })
})

describe('debounce', () => {
  afterEach(() => {
    vi.useRealTimers()
  })

  it('runs once after a burst of reading notices', () => {
    vi.useFakeTimers()
    const refresh = vi.fn()
    const schedule = debounce(refresh, 300)

    schedule()
    schedule()
    schedule()
    expect(refresh).not.toHaveBeenCalled()

    vi.advanceTimersByTime(299)
    expect(refresh).not.toHaveBeenCalled()

    vi.advanceTimersByTime(1)
    expect(refresh).toHaveBeenCalledTimes(1)
  })

  it('does not refresh after cancel', () => {
    vi.useFakeTimers()
    const refresh = vi.fn()
    const schedule = debounce(refresh, 300)

    schedule()
    schedule.cancel()
    vi.advanceTimersByTime(300)

    expect(refresh).not.toHaveBeenCalled()
  })
})
