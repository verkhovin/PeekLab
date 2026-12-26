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
  rated: boolean
  changes: Values
  base(name: string): string
  onRated(rated: boolean): void
  onChange(name: string, value: string | null): void
  onPreset(id: string): void
  onReset(names: string[]): void
}

const difficulty = ['easy', 'normal', 'hard']
const open = ['Weapons', 'Situation']

export function SettingsPanel({ settings, weapons, defaults, presets, preset, mode, rating, rated, changes, base, onRated, onChange, onPreset, onReset }: Props) {
  // The others are next to the arenas, because they are not about difficulty.
  const used = settings.filter(s => s.name in defaults && s.affectsDifficulty)
  const levels = difficulty.flatMap(id => presets.filter(p => p.id === id && p.builtIn))
  const others = presets.filter(p => !levels.includes(p))
  // What a level sets is directly below the levels, so that everybody sees what they do.
  const skill = used.filter(s => [...levels, ...preset ? [preset] : []].some(p => s.name in p.settings))
  const rest = used.filter(s => !skill.includes(s))
  const groups = [...new Set(rest.map(s => s.group))].sort((a, b) => Number(open.includes(b)) - Number(open.includes(a)))
  const changed = (list: Setting[]) => list.filter(s => s.name in changes).map(s => s.name)
  const field = (s: Setting) => (
    <Field key={s.name} setting={s} weapons={weapons} value={changes[s.name] ?? base(s.name)} changed={s.name in changes}
      onChange={value => onChange(s.name, value === base(s.name) ? null : value)} onReset={() => onChange(s.name, null)} />
  )

  return (
    <section className="settings" aria-label="Difficulty">
      <h2>Difficulty</h2>
      {rating && (
        <div className="ways">
          <button aria-pressed={rated} onClick={() => onRated(true)}><strong>My rating</strong><small>The bots adapt to you</small></button>
          <button aria-pressed={!rated} onClick={() => onRated(false)}><strong>Custom</strong><small>You choose everything</small></button>
        </div>
      )}
      {rated && rating
        ? <RatingPanel mode={mode} rating={rating} blocked={used.filter(s => s.name in changes).map(s => s.label.toLowerCase())} onFair={() => onRated(true)} />
        : <>
            <div className="row">
              <h3>Bot skill</h3>
              {preset && changed(skill).length > 0 && <button className="link" onClick={() => onReset(changed(skill))}>Back to {preset.name}</button>}
            </div>
            <div className="levels">
              {[...levels, ...others].map(p => <button key={p.id} aria-pressed={preset === p} onClick={() => onPreset(p.id)}>{p.name}</button>)}
            </div>
            <p className="quiet">{preset ? `${preset.name} fills in these values. You can change each of them.` : 'A level fills in these values. You can change each of them.'}</p>
            <div className="skill">{skill.map(field)}</div>
            {groups.map(group => {
              const items = rest.filter(s => s.group === group)
              const count = changed(items).length
              return (
                <details key={group} open={open.includes(group)}>
                  <summary>{group}{count > 0 && <span className="badge">{count} changed</span>}</summary>
                  {items.map(field)}
                </details>
              )
            })}
          </>}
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
