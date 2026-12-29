export type SelectAction =
  | { kind: 'open'; active: number }
  | { kind: 'move'; active: number }
  | { kind: 'choose' }
  | { kind: 'close' }

type SelectState = {
  open: boolean
  active: number
  selected: number
  count: number
}

export function selectAction(key: string, state: SelectState): SelectAction | null {
  const last = state.count - 1
  if (!state.open) {
    switch (key) {
      case 'ArrowDown':
      case 'ArrowUp':
      case 'Enter':
      case ' ':
        return { kind: 'open', active: state.selected }
      case 'Home':
        return { kind: 'open', active: 0 }
      case 'End':
        return { kind: 'open', active: last }
      default:
        return null
    }
  }
  switch (key) {
    case 'ArrowDown':
      return { kind: 'move', active: Math.min(state.active + 1, last) }
    case 'ArrowUp':
      return { kind: 'move', active: Math.max(state.active - 1, 0) }
    case 'Home':
      return { kind: 'move', active: 0 }
    case 'End':
      return { kind: 'move', active: last }
    case 'Enter':
    case ' ':
    case 'Tab':
      return { kind: 'choose' }
    case 'Escape':
      return { kind: 'close' }
    default:
      return null
  }
}

/** Finds the option for typed text; a single letter moves on from the current option. */
export function matchTyped(labels: readonly string[], typed: string, active: number): number {
  const query = typed.toLowerCase()
  if (query === '') {
    return -1
  }
  const start = query.length === 1 ? active + 1 : active
  for (let step = 0; step < labels.length; step += 1) {
    const index = (start + step) % labels.length
    if (labels[index].toLowerCase().startsWith(query)) {
      return index
    }
  }
  return -1
}
