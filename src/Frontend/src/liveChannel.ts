export type LiveStatus = 'connecting' | 'live' | 'reconnecting' | 'offline'

export function liveLocation(payload: unknown): string | null {
  if (typeof payload !== 'object' || payload === null) {
    return null
  }
  const record = payload as Record<string, unknown>
  const value = record.location ?? record.Location
  return typeof value === 'string' && value.trim() !== '' ? value : null
}

export function liveStatusText(status: LiveStatus): string {
  if (status === 'live') {
    return 'Live'
  }
  if (status === 'reconnecting') {
    return 'Live updates reconnecting'
  }
  if (status === 'offline') {
    return 'Live updates unavailable'
  }
  return 'Connecting live updates'
}

export function debounce(fn: () => void, waitMs: number): (() => void) & { cancel: () => void } {
  let timer: ReturnType<typeof setTimeout> | undefined

  const run = () => {
    if (timer !== undefined) {
      clearTimeout(timer)
    }
    timer = setTimeout(() => {
      timer = undefined
      fn()
    }, waitMs)
  }

  run.cancel = () => {
    if (timer !== undefined) {
      clearTimeout(timer)
      timer = undefined
    }
  }

  return run
}
