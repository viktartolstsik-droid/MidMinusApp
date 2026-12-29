import { useEffect, useId, useRef, useState, type KeyboardEvent } from 'react'
import { matchTyped, selectAction } from './selectKeys.ts'

export type SelectOption = { value: string; label: string }

const typedPauseMs = 600

export function Select({
  label,
  value,
  options,
  onChange,
}: {
  label: string
  value: string
  options: readonly SelectOption[]
  onChange: (value: string) => void
}) {
  const id = useId()
  const [open, setOpen] = useState(false)
  const [active, setActive] = useState(0)
  const button = useRef<HTMLButtonElement>(null)
  const list = useRef<HTMLUListElement>(null)
  const typed = useRef({ text: '', at: 0 })
  const selected = Math.max(
    0,
    options.findIndex((option) => option.value === value),
  )

  useEffect(() => {
    if (open) {
      list.current?.children[active]?.scrollIntoView({ block: 'nearest' })
    }
  }, [open, active])

  const show = (index: number) => {
    setActive(index)
    setOpen(true)
  }

  const choose = (index: number) => {
    setOpen(false)
    if (options[index].value !== value) {
      onChange(options[index].value)
    }
  }

  const onKeyDown = (event: KeyboardEvent) => {
    // The page switches tabs on arrows and digits; keys pressed here belong to the list.
    event.stopPropagation()
    if (event.ctrlKey || event.metaKey || event.altKey) {
      return
    }

    const typing = event.timeStamp - typed.current.at < typedPauseMs && typed.current.text !== ''
    if (event.key.length === 1 && (event.key !== ' ' || typing)) {
      event.preventDefault()
      const text = (typing ? typed.current.text : '') + event.key
      typed.current = { text, at: event.timeStamp }
      const labels = options.map((option) => option.label)
      const from = open ? active : selected
      const repeated = [...text].every((letter) => letter === text[0])
      const match = matchTyped(labels, repeated ? text[0] : text, from)
      if (match >= 0) {
        show(match)
      }
      return
    }

    const action = selectAction(event.key, { open, active, selected, count: options.length })
    if (!action) {
      return
    }
    if (event.key !== 'Tab') {
      event.preventDefault()
    }
    switch (action.kind) {
      case 'open':
      case 'move':
        show(action.active)
        break
      case 'choose':
        choose(active)
        break
      case 'close':
        setOpen(false)
        break
    }
  }

  return (
    <div className="select-group">
      <span className="field-label" id={`${id}-label`} onClick={() => button.current?.focus()}>
        {label}
      </span>
      <div className={open ? 'select-field is-open' : 'select-field'}>
        <button
          ref={button}
          type="button"
          role="combobox"
          className="select-button"
          aria-labelledby={`${id}-label`}
          aria-haspopup="listbox"
          aria-expanded={open}
          aria-controls={`${id}-list`}
          aria-activedescendant={open ? `${id}-${active}` : undefined}
          onClick={() => (open ? setOpen(false) : show(selected))}
          onKeyDown={onKeyDown}
          onBlur={() => setOpen(false)}
        >
          {options[selected].label}
        </button>
        <ul
          ref={list}
          id={`${id}-list`}
          className="select-list"
          role="listbox"
          aria-labelledby={`${id}-label`}
          hidden={!open}
          // Keeps focus on the button, so a click or a scroll does not close the list early.
          onMouseDown={(event) => event.preventDefault()}
        >
          {options.map((option, index) => (
            <li
              key={option.value}
              id={`${id}-${index}`}
              role="option"
              aria-selected={index === selected}
              className={index === active ? 'is-active' : undefined}
              onMouseMove={() => setActive(index)}
              onClick={() => choose(index)}
            >
              {option.label}
            </li>
          ))}
        </ul>
      </div>
    </div>
  )
}
