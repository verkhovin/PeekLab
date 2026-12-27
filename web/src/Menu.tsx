import { useRef, useState } from 'react'

/** For what is rarely needed. Closes after a choice, a click somewhere else, or Escape. */
export function Menu({ disabled, onGuide, onQuit }: { disabled: boolean; onGuide?(): void; onQuit(): void }) {
  const [open, setOpen] = useState(false)
  const button = useRef<HTMLButtonElement>(null)
  return (
    <div className="menu"
      onBlur={e => { if (!e.currentTarget.contains(e.relatedTarget)) setOpen(false) }}
      onKeyDown={e => { if (e.key === 'Escape' && open) { setOpen(false); button.current?.focus() } }}>
      <button ref={button} className="burger" aria-label="Menu" aria-expanded={open} disabled={disabled} onClick={() => setOpen(!open)}>
        <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M4 7h16M4 12h16M4 17h16" /></svg>
      </button>
      {open && !disabled && (
        <div className="choices">
          {onGuide && <button onClick={() => { setOpen(false); onGuide() }}>How it works</button>}
          <button aria-describedby="quit-help" onClick={() => { setOpen(false); onQuit() }}>Quit PeekLab</button>
          <p id="quit-help" role="tooltip">Stops PeekLab, and the practice server if it is running. Your game stays open.</p>
        </div>
      )}
    </div>
  )
}
