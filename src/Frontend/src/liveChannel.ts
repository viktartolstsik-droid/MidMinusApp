export type LiveStatus = 'connecting' | 'live' | 'reconnecting' | 'offline'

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
