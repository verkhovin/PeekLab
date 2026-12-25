import { useEffect, useMemo, useState } from 'react'
import { api, type ArenaSet, type Library, type Live, type Setting } from './api'
import type { Act } from './App'
import { baseValue, chosen, difficultyOf, key, mapName, presetsFor, ratingOf, readPlan, setsFor, toggle, usableChanges, type Plan } from './plan'
import { SettingsPanel } from './SettingsPanel'

// The number went up when My rating became the first choice.
const saved = 'peeklab.plan.2'

interface Props { live: Live; library: Library; settings: Setting[]; weapons: string[]; act: Act }

export function Practice({ live, library, settings, weapons, act }: Props) {
  const [plan, setPlan] = useState<Plan>(() => readPlan(localStorage.getItem(saved)))
  useEffect(() => localStorage.setItem(saved, JSON.stringify(plan)), [plan])

  const { game, ratings } = live
  const session = game?.session
  // Chat commands can start a session too. The page then shows that one.
  const playing = session && JSON.stringify([session.mode, session.arenas.map(a => key(a.set, a.id))])
  useEffect(() => {
    if (!playing) return
    const [mode, arenas] = JSON.parse(playing) as [string, string[]]
    setPlan(p => ({ ...p, mode, arenas }))
  }, [playing])
  const choices = session && JSON.stringify([session.preset ?? null, session.changes])
  useEffect(() => {
    if (!choices) return
    const [preset, changes] = JSON.parse(choices) as [string | null, Plan['changes']]
    setPlan(p => ({ ...p, preset, changes }))
  }, [choices])

  const mode = game?.modes.find(m => m.id === plan.mode) ?? game?.modes[0]
  const map = game?.map ?? ''
  const sets = useMemo(() => setsFor(library.sets, mode?.id ?? '', map), [library, mode?.id, map])
  const presets = presetsFor(library.presets, mode?.id ?? '')
  const preset = difficultyOf(plan, presets, ratings, mode?.id ?? '')

  if (!game || !mode) {
    return (
      <section className="empty">
        <h1>{live.server.status === 'starting' ? 'The server is starting' : 'Start the server to practise'}</h1>
        <p>{live.server.status === 'starting'
          ? 'This takes about half a minute. Then you can join and choose what to practise.'
          : 'Choose a map at the top right and press Start server. It runs on this PC, and only you can join.'}</p>
      </section>
    )
  }

  const arenas = chosen(plan, sets)
  const picked = new Set(arenas.map(a => key(a.set, a.arena)))
  const isLive = session?.mode === mode.id
  const same = isLive && session.arenas.length === arenas.length && session.arenas.every(a => picked.has(key(a.set, a.id)))
  const current = session && session.current !== undefined ? session.arenas[session.current] : undefined

  // During a session of this mode, changes go to the game and come back from there.
  const setChange = (name: string, value: string | null) => {
    if (isLive) { void act(() => value === null ? api.reset(name) : api.set(name, value)); return }
    setPlan(p => {
      const { [name]: _, ...rest } = p.changes
      return { ...p, changes: value === null ? rest : { ...rest, [name]: value } }
    })
  }
  const setPreset = (id: string | null) => {
    if (isLive) void act(() => api.preset(id))
    else setPlan(p => ({ ...p, preset: id }))
  }
  const resetAll = () => {
    if (isLive) void act(() => api.reset(null))
    else setPlan(p => ({ ...p, changes: {} }))
  }
  const start = () => act(() => api.startPractice(mode.id, arenas, preset?.id ?? null, usableChanges(plan.changes, mode.settings)))

  // Turning it off goes back to normal, unless that is endless too.
  const stay = () => session?.values.repeatCount !== '0' ? api.repeat(0)
    : session.changes.repeatCount === '0' && baseValue('repeatCount', mode.settings, preset) !== '0' ? api.reset('repeatCount') : api.repeat(1)

  const hint = game.player === 'none' ? 'Press Join, and choose a team in the game.'
    : game.player === 'noTeam' ? 'Choose a team in the game first.'
    : arenas.length === 0 ? (sets.length === 0 ? `There are no ${mode.name} arenas for ${mapName(map)}.` : 'Choose at least one arena.')
    : null

  return (
    <>
      <div className="practice">
        <div className="left">
          <section aria-label="Mode" className="modes">
            {game.modes.map(m => (
              <button key={m.id} className="mode" aria-pressed={m.id === mode.id} onClick={() => setPlan(p => p.mode === m.id ? p : { ...p, mode: m.id, arenas: null })}>
                <Glyph mode={m.id} />
                <strong>{m.name}</strong>
                {ratings && <em title={`Your rating in ${m.name}`}>{Math.round(ratingOf(ratings, m.id).value)}</em>}
                <span>{m.description}</span>
              </button>
            ))}
          </section>
          <section aria-label="Arenas" className="arenas">
            {sets.length === 0 && <p className="quiet">There are no {mode.name} arenas for {mapName(map)}. Import some in the Library, or start the server with another map.</p>}
            {sets.map(set => (
              <ArenaGroup key={set.id} set={set} picked={picked} now={current && current.set === set.id ? current.id : undefined}
                onToggle={keys => setPlan(p => toggle({ ...p, mode: mode.id }, sets, keys))} />
            ))}
          </section>
        </div>
        <SettingsPanel settings={settings} weapons={weapons} defaults={mode.settings} presets={presets} preset={preset}
          mode={mode.name} rating={ratings && ratingOf(ratings, mode.id)} changes={usableChanges(plan.changes, mode.settings)}
          base={name => baseValue(name, mode.settings, preset)} onChange={setChange} onPreset={setPreset} onResetAll={resetAll} />
      </div>
      <footer className="play">
        {session
          ? <>
              <div className="now">
                <strong>{current?.name ?? 'Getting ready…'}</strong>
                <span className="quiet">
                  {game.modes.find(m => m.id === session.mode)?.name}, {session.reps === 0 ? 'no reps yet' : `${session.won} of ${session.reps} won`}
                </span>
              </div>
              {!same && <button className="main" disabled={hint !== null} onClick={start}>Switch to this selection</button>}
              <button onClick={() => act(() => api.practice('prev'))}>Previous arena</button>
              <button onClick={() => act(() => api.practice('next'))}>Next arena</button>
              <button onClick={() => act(() => api.practice('restart'))}>Restart rep</button>
              <button aria-pressed={session.values.repeatCount === '0'} onClick={() => act(stay)}>Stay on this arena</button>
              <button className="stop" onClick={() => act(() => api.practice('stop'))}>Stop practice</button>
            </>
          : <>
              <div className="now">
                <strong>{mode.name}</strong>
                <span className="quiet">{hint ?? `${arenas.length} ${arenas.length === 1 ? 'arena' : 'arenas'}, ${preset?.name ?? 'no preset'}`}</span>
              </div>
              <button className="main big" disabled={hint !== null} onClick={start}>Start practice</button>
            </>}
      </footer>
    </>
  )
}

function ArenaGroup({ set, picked, now, onToggle }: { set: ArenaSet; picked: Set<string>; now?: string; onToggle(keys: string[]): void }) {
  const keys = set.arenas.map(a => key(set.id, a.id))
  const all = keys.every(k => picked.has(k))
  return (
    <div className="group">
      <div className="row">
        <h2>{set.name}</h2>
        <button className="link" onClick={() => onToggle(keys)}>{all ? 'Choose none' : 'Choose all'}</button>
      </div>
      <ul>
        {set.arenas.map((a, i) => (
          <li key={a.id}>
            <label className={now === a.id ? 'arena current' : 'arena'}>
              <input type="checkbox" checked={picked.has(keys[i]!)} onChange={() => onToggle([keys[i]!])} />
              <span>{a.name}</span>
              <small>{now === a.id ? 'playing' : `${a.spots} spots`}</small>
            </label>
          </li>
        ))}
      </ul>
    </div>
  )
}

/** The situation of a mode seen from above: walls grey, you amber, bots red. Unknown modes get only a wall. */
function Glyph({ mode }: { mode: string }) {
  return (
    <svg viewBox="0 0 96 48" aria-hidden="true">
      {mode === 'repeek' && <>
        <path className="wall" d="M34 4h10v26H34z" /><path className="sight" d="M22 38 82 14" />
        <circle className="you" cx="22" cy="38" r="5" /><circle className="you ghost" cx="22" cy="18" r="5" /><path className="move" d="M22 26v5" /><circle className="bot" cx="82" cy="14" r="5" />
      </>}
      {mode === 'hold' && <>
        <path className="wall" d="M58 4h8v13h-8zM58 31h8v13h-8z" /><path className="sight" d="M18 24h64" />
        <circle className="you" cx="18" cy="24" r="5" /><circle className="bot" cx="80" cy="24" r="5" /><circle className="bot ghost" cx="80" cy="8" r="5" /><circle className="bot ghost" cx="80" cy="40" r="5" />
      </>}
      {mode === 'clear' && <>
        <path className="wall" d="M30 4h8v18h-8zM56 26h8v18h-8z" /><path className="route" d="M12 40h34V10h36" />
        <circle className="you" cx="12" cy="40" r="5" /><circle className="bot" cx="22" cy="10" r="5" /><circle className="bot" cx="74" cy="36" r="5" /><circle className="bot ghost" cx="88" cy="22" r="5" />
      </>}
      {!['repeek', 'hold', 'clear'].includes(mode) && <path className="wall" d="M43 8h10v32H43z" />}
    </svg>
  )
}
