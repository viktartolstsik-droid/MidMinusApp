import { describe, expect, it } from 'vitest'
import { matchTyped, selectAction } from './selectKeys.ts'

const closed = { open: false, active: 0, selected: 2, count: 4 }
const open = { open: true, active: 2, selected: 2, count: 4 }

describe('select keys', () => {
  it('opens on the selected option', () => {
    expect(selectAction('ArrowDown', closed)).toEqual({ kind: 'open', active: 2 })
    expect(selectAction('Enter', closed)).toEqual({ kind: 'open', active: 2 })
    expect(selectAction('End', closed)).toEqual({ kind: 'open', active: 3 })
  })

  it('leaves Tab and Escape alone while closed', () => {
    expect(selectAction('Tab', closed)).toBeNull()
    expect(selectAction('Escape', closed)).toBeNull()
  })

  it('moves inside the list and stops at the ends', () => {
    expect(selectAction('ArrowDown', open)).toEqual({ kind: 'move', active: 3 })
    expect(selectAction('ArrowDown', { ...open, active: 3 })).toEqual({ kind: 'move', active: 3 })
    expect(selectAction('ArrowUp', { ...open, active: 0 })).toEqual({ kind: 'move', active: 0 })
    expect(selectAction('Home', open)).toEqual({ kind: 'move', active: 0 })
  })

  it('chooses or closes', () => {
    expect(selectAction('Enter', open)).toEqual({ kind: 'choose' })
    expect(selectAction('Tab', open)).toEqual({ kind: 'choose' })
    expect(selectAction('Escape', open)).toEqual({ kind: 'close' })
  })
})

describe('typed search', () => {
  const labels = ['All', 'Kitchen', 'Living Room', 'Lobby']

  it('cycles through options that share a first letter', () => {
    expect(matchTyped(labels, 'l', 0)).toBe(2)
    expect(matchTyped(labels, 'l', 2)).toBe(3)
    expect(matchTyped(labels, 'l', 3)).toBe(2)
  })

  it('narrows by longer text, including spaces', () => {
    expect(matchTyped(labels, 'lo', 2)).toBe(3)
    expect(matchTyped(labels, 'living r', 2)).toBe(2)
  })

  it('reports no match', () => {
    expect(matchTyped(labels, 'z', 0)).toBe(-1)
    expect(matchTyped(labels, '', 0)).toBe(-1)
  })
})
