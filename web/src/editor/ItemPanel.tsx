import { useEffect, useId, useState } from 'react'
import { itemAt, itemsOf, kindName, moveZone, renameBot, change, leaderOf, possibleLeaders, toId, toggleStyle, allStyles, type Arena, type Bot, type Mark, type Ref, type Side, type Spawn, type Style, type Swing, type Zone } from './model'
import type { Surface } from './surface'
import { levelName } from './MapView'

interface Props { arena: Arena; item: Ref; marks: Mark[]; surface: Surface; onChange(arena: Arena, refs?: Ref[]): void; onSay(text: string): void }

export function ItemPanel({ arena, item, marks, surface, onChange, onSay }: Props) {
  const found = itemAt(arena, item)!
  const set = (fields: Partial<Spawn & Bot & Zone>) => onChange(change(arena, item, fields))
  const [x, y, z] = found.pos
  const levels = surface.at(x, y)
  const level = levels.length > 1 ? levels.reduce((best, p, i) => Math.abs(p[2] - z) < Math.abs(levels[best]![2] - z) ? i : best, 0) : 0

  return (
    <>
      <h2>{item.kind === 'bot' ? 'Bot' : `${kindName[item.kind]} ${item.index + 1}`}</h2>
      {marks.map((m, i) => <p key={i} className={m.isError ? 'bad' : 'warn'}>{m.text}</p>)}
      {item.kind === 'spawn' && <SpawnFields spawn={found as Spawn} all={itemsOf(arena, 'spawn').length} set={set} />}
      {item.kind === 'bot' && <BotFields arena={arena} bot={found as Bot} set={set} onSay={onSay} onRename={id => onChange(renameBot(arena, item.index, id))} />}
      {item.kind === 'zone' && (
        <ZoneFields arena={arena} zone={found as Zone} set={set}>
          <div className="field"><span>Place in the route</span>
            <button disabled={item.index === 0} onClick={() => onChange(moveZone(arena, item.index, -1), [{ kind: 'zone', index: item.index - 1 }])}>Earlier</button>
            <button disabled={item.index === itemsOf(arena, 'zone').length - 1} onClick={() => onChange(moveZone(arena, item.index, 1), [{ kind: 'zone', index: item.index + 1 }])}>Later</button>
          </div>
        </ZoneFields>
      )}
      {levels.length > 1 && (
        <Choice label="Level" value={String(level)} options={levels.map((_, i) => [String(i), levelName(i, levels.length)])} onChange={i => set({ pos: levels[Number(i)]! })} />
      )}
    </>
  )
}

function SpawnFields({ spawn, all, set }: { spawn: Spawn; all: number; set(fields: Partial<Spawn>): void }) {
  return (
    <>
      <p className="quiet">{all === 1 ? 'Every rep begins here. With more player starts, each rep picks one at random.' : `1 in ${all} reps begins here. All player starts have the same bots.`}</p>
      {/* In the game, a positive angle looks down. */}
      <NumberField label="Looks up or down" unit="degrees up" value={-(spawn.pitch ?? 0)} min={-89} max={89} onChange={up => set({ pitch: up === 0 ? 0 : -up })} />
    </>
  )
}

function BotFields({ arena, bot, set, onRename, onSay }: { arena: Arena; bot: Bot; set(fields: Partial<Bot>): void; onRename(id: string): void; onSay(text: string): void }) {
  const swing = bot.swing
  const leader = leaderOf(bot), leaders = possibleLeaders(arena, bot)
  const sometimes = (bot.chance ?? 1) < 1
  // A partner that comes after one and a half seconds is not a trade any more.
  const wait = (id: string | null) => setSwing({ afterDeathOf: id, ...id !== null && !leader && { minDelayMs: 150, maxDelayMs: 500 }, ...id === null && { minDelayMs: 300, maxDelayMs: 1500 } })
  const setSwing = (fields: Partial<Swing>) => set({ swing: { ...swing!, ...fields } })
  const rename = (text: string) => {
    const id = toId(text)
    if (id === bot.id) return
    if (id === '') return onSay('A bot needs a name with letters or digits.')
    if (itemsOf(arena, 'bot').some(b => (b as Bot).id === id)) return onSay(`Another bot already has the name ${id}.`)
    onRename(id)
  }
  return (
    <>
      <TextField label="Name" value={bot.id} onChange={rename} />
      <Choice label="Stance" value={bot.stance ?? 'stand'} options={[['stand', 'Stands'], ['crouch', 'Crouches']]} onChange={stance => set({ stance: stance as Bot['stance'] })} />
      <Choice label="Swing" value={directions(swing)} options={[['', 'No'], ['left', 'Left'], ['right', 'Right'], ['left,right', 'Both']]}
        onChange={d => set({ swing: d === '' ? null : { ...swing ?? { minDelayMs: 300, maxDelayMs: 1500, maxDistance: 80 }, directions: d.split(',') as Side[] } })} />
      {swing && (
        <>
          <Choice label="Movement" value={swing.styles ? 'own' : 'natural'} options={[['natural', 'Natural'], ['own', 'Limited']]}
            onChange={v => setSwing({ styles: v === 'natural' ? undefined : swing.styles ?? [...allStyles] })} />
          {swing.styles ? (
            <>
              <p className="quiet">The bot only does what is on here, so it is easier to predict. Switch off what it should never do.</p>
              {styles.map(([id, name, title]) => (
                <label key={id} className="check long"><input type="checkbox" checked={swing.styles!.includes(id)} onChange={() => setSwing({ styles: toggleStyle(swing.styles, id) })} /><span>{name}: {title}</span></label>
              ))}
            </>
          ) : <p className="quiet">The bot moves like a player: something else in every swing, and only what fits its place.</p>}
          {(leader || leaders.length > 0) && (
            <Choice label="When" value={leader ? 'after' : 'own'} options={[['own', 'By itself'], ['after', 'When a bot dies']]} onChange={w => w === 'own' ? leader && wait(null) : !leader && wait(leaders[0]!.id)} />
          )}
          {leader && (
            <>
              <label className="field">Waits for
                <select value={leader} onChange={e => wait(e.target.value)}>{[...new Set([leader, ...leaders.map(b => b.id)])].map(id => <option key={id} value={id}>{id}</option>)}</select>
              </label>
              <p className="quiet">When {leader} dies, this bot swings to trade the kill. It only plays in reps with {leader}.</p>
            </>
          )}
          <NumberField label="Farthest" unit="units" value={swing.maxDistance} min={1} max={1000} onChange={maxDistance => setSwing({ maxDistance })} />
          <p className="quiet">The length of the arrow on the map. The bot usually stops earlier, soon after it comes into your view.</p>
          {/* The other one follows, so that they always fit. */}
          <NumberField label="Shortest wait" unit="ms" value={swing.minDelayMs} min={0} max={60000} whole onChange={n => setSwing({ minDelayMs: n, maxDelayMs: Math.max(n, swing.maxDelayMs) })} />
          <NumberField label="Longest wait" unit="ms" value={swing.maxDelayMs} min={0} max={60000} whole onChange={n => setSwing({ maxDelayMs: n, minDelayMs: Math.min(n, swing.minDelayMs) })} />
        </>
      )}
      <Choice label="Plays" value={sometimes ? 'some' : 'always'} options={[['always', 'Always'], ['some', 'Sometimes']]} onChange={v => v === 'some' ? !sometimes && set({ chance: 0.5 }) : set({ chance: 1 })} />
      {sometimes && <NumberField label="Chance" unit="%" value={Math.round(bot.chance! * 100)} min={1} max={99} whole onChange={n => set({ chance: n / 100 })} />}
      <p className="quiet">{leader ? `It plays ${sometimes ? 'in some of the reps' : 'in every rep'} that ${leader} plays in.` : sometimes ? 'It is left out in the other reps, and so are the bots that wait for its death.' : 'It is in every rep, unless "Most bots" allows fewer than the arena has.'}</p>
      <NumberField label="Random shift" unit="units" value={bot.jitterRadius ?? 0} min={0} max={128} onChange={jitterRadius => set({ jitterRadius })} />
      <p className="quiet">The shift moves the bot a little in every rep.</p>
    </>
  )
}
const styles: [Style, string, string][] = [
  ['wide', 'Wide', 'steps out, stops and fights'],
  ['jiggle', 'Jiggle', 'steps out, shoots a few bullets and hides again'],
  ['slide', 'Slide', 'steps out, runs straight back and crouches at speed, while shooting'],
  ['shoulder', 'Shoulder', 'shows itself without a shot, and comes out for real right after it'],
  ['strafe', 'Strafe', 'changes sides between its bursts, in and out of cover'],
  ['run', 'Run', 'runs on into the open, then stops and fights'],
  ['crouch', 'Crouch', 'crouches while it stops'],
]
const directions = (swing: Swing | null | undefined) => ['left', 'right'].filter(d => swing?.directions.includes(d as Side)).join(',')

function ZoneFields({ arena, zone, set, children }: { arena: Arena; zone: Zone; set(fields: Partial<Zone>): void; children: React.ReactNode }) {
  const active = zone.activates ?? []
  // Bots without a swing are always in place, so there is nothing to start.
  const bots = (itemsOf(arena, 'bot') as Bot[]).filter(b => (b.swing && !leaderOf(b)) || active.includes(b.id))
  return (
    <>
      <NumberField label="Size" unit="units" value={zone.radius} min={1} max={10000} onChange={radius => set({ radius })} />
      {children}
      <h3>Bots that swing when the player gets here</h3>
      <p className="quiet">{bots.length === 0 ? 'No bot in this arena swings yet.' : 'Two bots in one zone come out together, unless you give them different waits. A bot without a zone comes out when the player gets near it.'}</p>
      {bots.map(b => (
        <label key={b.id} className="check"><input type="checkbox" checked={active.includes(b.id)} onChange={() => set({ activates: active.includes(b.id) ? active.filter(a => a !== b.id) : [...active, b.id] })} />{b.id}</label>
      ))}
    </>
  )
}

export function TextField({ label, value, onChange, max = 80 }: { label: string; value: string; max?: number; onChange(value: string): void }) {
  const [typed, setTyped] = useState(value)
  useEffect(() => setTyped(value), [value])
  const commit = () => { if (typed.trim() !== value) onChange(typed.trim()); setTyped(value) }
  return (
    <label className="field">{label}
      <input value={typed} maxLength={max} autoComplete="off" onChange={e => setTyped(e.target.value)} onBlur={commit}
        onKeyDown={e => { if (e.key === 'Enter') commit(); if (e.key === 'Escape') setTyped(value) }} />
    </label>
  )
}

interface NumberProps { label: string; unit: string; value: number; min: number; max: number; whole?: boolean; onChange(value: number): void }

export function NumberField({ label, unit, value, min, max, whole, onChange }: NumberProps) {
  const id = useId()
  const shown = String(Math.round(value * 1000) / 1000)
  const [typed, setTyped] = useState(shown)
  useEffect(() => setTyped(shown), [shown])
  const text = typed.trim().replace(',', '.')
  const n = Number(text)
  const bad = !/^-?\d+(\.\d+)?$/.test(text) || n < min || n > max || (whole === true && !Number.isInteger(n))
  const commit = () => { if (bad) setTyped(shown); else if (typed !== shown) onChange(n) }
  return (
    <div className="field">
      <label htmlFor={id}>{label}</label>
      <span className="number">
        <input id={id} inputMode="decimal" autoComplete="off" value={typed} aria-invalid={bad} onChange={e => setTyped(e.target.value)} onBlur={commit}
          onKeyDown={e => { if (e.key === 'Enter') commit(); if (e.key === 'Escape') setTyped(shown) }} />
        <small className={bad ? 'bad' : ''}>{bad ? `${min} to ${max}` : unit}</small>
      </span>
    </div>
  )
}

function Choice({ label, value, options, onChange }: { label: string; value: string; options: [string, string][]; onChange(value: string): void }) {
  return (
    <div className="field" role="group" aria-label={label}><span>{label}</span>
      <span className="choice">{options.map(([id, name]) => <button key={id} aria-pressed={id === value} onClick={() => onChange(id)}>{name}</button>)}</span>
    </div>
  )
}
