import { useEffect, useId, useState } from 'react'
import type { Preset, Rating, Setting, Values } from './api'
import { parse, weaponName } from './plan'
import { RatingPanel } from './RatingPanel'

interface Props {
  settings: Setting[]
  weapons: string[]
  /** The settings that the mode uses. The others are not shown. */
  defaults: Values
  presets: Preset[]
  preset?: Preset
  /** The name of the mode, and the player's rating in it. */
  mode: string
  rating?: Rating
  changes: Values
  base(name: string): string
  onChange(name: string, value: string | null): void
  onPreset(id: string | null): void
  onResetAll(): void
}

const difficulty = ['easy', 'normal', 'hard']
const open = ['Weapons', 'Situation']

export function SettingsPanel({ settings, weapons, defaults, presets, preset, mode, rating, changes, base, onChange, onPreset, onResetAll }: Props) {
  const used = settings.filter(s => s.name in defaults)
  const groups = [...new Set(used.map(s => s.group))].sort((a, b) => Number(open.includes(b)) - Number(open.includes(a)))
  const levels = difficulty.flatMap(id => presets.filter(p => p.id === id && p.builtIn))
  const others = presets.filter(p => !levels.includes(p))
  const rated = preset?.id === 'rating'
  const count = Object.keys(changes).length

  return (
    <section className="settings" aria-label="Difficulty and settings">
      <h2>Difficulty</h2>
      <div className="levels">
        {rating && <button aria-pressed={rated} onClick={() => onPreset('rating')}>My rating</button>}
        {levels.map(p => <button key={p.id} aria-pressed={preset === p} onClick={() => onPreset(p.id)}>{p.name}</button>)}
      </div>
      {rated && rating && <RatingPanel mode={mode} rating={rating} blocked={used.filter(s => s.affectsDifficulty && s.name in changes).map(s => s.label.toLowerCase())} />}
      {(others.length > 0 || !preset) && (
        <label className="field">Other preset
          <select value={preset && others.includes(preset) ? preset.id : ''} onChange={e => onPreset(e.target.value || (levels[1]?.id ?? null))}>
            <option value="">None</option>
            {others.map(p => <option key={p.id} value={p.id}>{p.name}</option>)}
          </select>
        </label>
      )}
      <div className="row">
        <h2>Settings</h2>
        {count > 0 && <button className="link" onClick={onResetAll}>Undo {count === 1 ? '1 change' : `${count} changes`}</button>}
      </div>
      {groups.map(group => {
        const items = used.filter(s => s.group === group)
        const changed = items.filter(s => s.name in changes).length
        return (
          <details key={group} open={open.includes(group)}>
            <summary>{group}{changed > 0 && <span className="badge">{changed} changed</span>}</summary>
            {items.map(s => (
              <Field key={s.name} setting={s} weapons={weapons} value={changes[s.name] ?? base(s.name)} changed={s.name in changes}
                onChange={value => onChange(s.name, value === base(s.name) ? null : value)} onReset={() => onChange(s.name, null)} />
            ))}
          </details>
        )
      })}
    </section>
  )
}

interface FieldProps { setting: Setting; weapons: string[]; value: string; changed: boolean; onChange(value: string): void; onReset(): void }

export function Field({ setting, weapons, value, changed, onChange, onReset }: FieldProps) {
  const id = useId()
  const [typed, setTyped] = useState(value)
  useEffect(() => setTyped(value), [value])
  const number = setting.kind === 'whole' || setting.kind === 'number'
  const bad = number && parse(setting, typed) === null

  const commit = () => {
    const next = parse(setting, typed)
    if (next === null) setTyped(value)
    else if (next !== value) onChange(next)
  }

  return (
    <div className={changed ? 'field changed' : 'field'}>
      <label htmlFor={id}>{setting.label}</label>
      {changed && <button className="link" onClick={onReset} aria-label={`Undo ${setting.label}`}>Undo</button>}
      {setting.kind === 'switch' && <input id={id} type="checkbox" className="switch" checked={value === 'true'} onChange={e => onChange(String(e.target.checked))} />}
      {setting.kind === 'weapon' && (
        <select id={id} value={value} onChange={e => onChange(e.target.value)}>{weapons.map(w => <option key={w} value={w}>{weaponName(w)}</option>)}</select>
      )}
      {number && (
        <span className="number">
          <input id={id} inputMode="decimal" autoComplete="off" value={typed} aria-invalid={bad} onChange={e => setTyped(e.target.value)} onBlur={commit}
            onKeyDown={e => { if (e.key === 'Enter') commit(); if (e.key === 'Escape') setTyped(value) }} />
          <small className={bad ? 'bad' : ''}>{bad ? `${setting.min} to ${setting.max}` : setting.unit}</small>
        </span>
      )}
    </div>
  )
}
