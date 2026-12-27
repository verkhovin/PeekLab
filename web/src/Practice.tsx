import { useEffect, useMemo, useState } from 'react'
import { api, type ArenaResults, type ArenaSet, type Library, type Live, type MapInfo, type Mode, type Setting } from './api'
import type { Act } from './App'
import { activeChanges, baseValue, chosen, difficultyOf, follow, isOff, key, mapName, presetsFor, ratingOf, readPlan, resultText, setsFor, toggle, usableChanges, withLevel, type Plan } from './plan'
import { ArenaPreview, useMap } from './ArenaPreview'
import { ModePicker, NextStep } from './ModePicker'
import { RatingPanel } from './RatingPanel'
import { SettingsPanel } from './SettingsPanel'

// The number went up when My rating and Custom became separate.
const saved = 'peeklab.plan.3'

interface Props { live: Live; map: string; modes: Mode[]; library: Library; settings: Setting[]; weapons: string[]; act: Act; onMake(map: string, mode: string): void
  guide: boolean; guideCalls: number; onHideGuide(): void; onEditor(): void }

export function Practice({ live, map, modes: known, library, settings, weapons, act, onMake, guide, guideCalls, onHideGuide, onEditor }: Props) {
  const [plan, setPlan] = useState<Plan>(() => readPlan(localStorage.getItem(saved)))
  useEffect(() => localStorage.setItem(saved, JSON.stringify(plan)), [plan])

  const [picking, setPicking] = useState(true)
  useEffect(() => { if (guideCalls > 0) setPicking(true) }, [guideCalls])
  const ground = useMap(map)
  /** The mode that starts as soon as the player is on the server. */
  const [waiting, setWaiting] = useState<string>()

  const { game, ratings } = live
  const session = game?.session
  // Chat commands can start a session too. The page then shows that one.
  const playing = session && JSON.stringify([session.mode, session.arenas.map(a => key(a.set, a.id))])
  useEffect(() => {
    if (!playing) return
    const [mode, arenas] = JSON.parse(playing) as [string, string[]]
    setPlan(p => ({ ...p, mode, arenas }))
  }, [playing])
  const running = session?.mode
  useEffect(() => { if (running) { setPicking(false); setWaiting(undefined) } }, [running])
  const choices = session && JSON.stringify([session.preset ?? null, session.changes])
  useEffect(() => {
    if (!choices) return
    const [preset, changes] = JSON.parse(choices) as [string | null, Plan['changes']]
    setPlan(p => follow(p, preset, changes, settings))
  }, [choices, settings])

  const modes = game?.modes ?? known
  const mode = modes.find(m => m.id === plan.mode) ?? modes[0]
  const sets = useMemo(() => setsFor(library.sets, mode?.id ?? '', map), [library, mode?.id, map])
  const presets = presetsFor(library.presets, mode?.id ?? '')
  const preset = difficultyOf(plan, presets, ratings, mode?.id ?? '')

  const rated = plan.rated && ratings !== undefined

  const { server } = live
  const hint = server.nextMap ? `${mapName(server.nextMap)} is loading.`
    : server.status === 'starting' ? 'The server is starting, which takes about half a minute.'
    : server.status === 'stopping' ? 'The server is stopping.'
    : isOff(server) ? (map === '' ? 'Choose a map at the top right.' : `Start also starts the server on ${mapName(map)}. It runs on this PC, and only you can join.`)
    : !game ? 'Waiting for the server.'
    : game.player === 'none' ? 'Join the server.'
    : game.player === 'noTeam' ? 'Choose a team in the game.'
    : null

  /** The plan with this mode. The arenas of another mode do not fit. */
  const planFor = (m: Mode): Plan => plan.mode === m.id ? plan
    : { ...plan, mode: m.id, arenas: session?.mode === m.id ? session.arenas.map(a => key(a.set, a.id)) : null }
  const arenasFor = (m: Mode) => chosen(planFor(m), setsFor(library.sets, m.id, map))
  const start = (m: Mode) => {
    const difficulty = difficultyOf(plan, presetsFor(library.presets, m.id), ratings, m.id)
    void act(() => api.startPractice(m.id, arenasFor(m), difficulty?.id ?? null, usableChanges(activeChanges(plan, rated, settings), m.settings)))
  }

  // When the server stops or fails, nothing starts by itself any more.
  const { status } = server
  useEffect(() => { if (status !== 'starting' && status !== 'ready') setWaiting(undefined) }, [status])
  useEffect(() => {
    if (!waiting || hint !== null) return
    setWaiting(undefined)
    const next = modes.find(m => m.id === waiting)
    if (next && arenasFor(next).length > 0) start(next)
  }, [waiting, hint])

  /** Starts the mode, or first what is missing for it. */
  const play = (m: Mode) => {
    if (hint === null) { start(m); return }
    setPlan(planFor(m))
    setWaiting(m.id)
    if (isOff(server)) void act(() => api.startServer(map)).then(ok => { if (!ok) setWaiting(undefined) })
  }
  const blocked = map === '' || status === 'stopping'
  const step = <NextStep text={isOff(server) ? 'Starting the server…' : hint ? `${hint}${game && !server.nextMap ? ' Practice then starts by itself.' : ''}` : 'Starting…'} onCancel={() => setWaiting(undefined)}
    join={game?.player === 'none' && !server.nextMap ? server.address : undefined} />

  if (picking || !mode) {
    return (
      <ModePicker modes={modes} map={map} running={running} ratings={ratings} hint={hint} blocked={blocked} waiting={waiting} step={step} onStart={play}
        summary={m => ({
          arenas: arenasFor(m).length,
          hasArenas: setsFor(library.sets, m.id, map).length > 0,
          difficulty: rated ? undefined : difficultyOf(plan, presetsFor(library.presets, m.id), ratings, m.id)?.name ?? 'Custom',
        })}
        onOpen={m => { setPlan(planFor(m)); setPicking(false) }} onMake={m => onMake(map, m.id)}
        guide={guide} onHideGuide={onHideGuide} onEditor={onEditor} />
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
  const setLevel = (id: string) => {
    if (isLive) void act(() => api.preset(id))
    else setPlan(p => withLevel(p, presets.find(x => x.id === id)!))
  }
  const setRated = (on: boolean) => {
    if (!isLive) { setPlan(p => ({ ...p, rated: on })); return }
    // The game forgets these changes while the rating is on, so they are sent again.
    const back = Object.entries(usableChanges(plan.changes, mode.settings)).filter(([name]) => settings.find(s => s.name === name)?.affectsDifficulty)
    void act(async () => {
      await api.preset(on ? 'rating' : presets.find(p => p.id === plan.preset)?.id ?? 'normal')
      if (!on) for (const [name, value] of back) await api.set(name, value)
    })
  }
  const undo = (names: string[]) => {
    if (isLive) void act(async () => { for (const name of names) await api.reset(name) })
    else setPlan(p => ({ ...p, changes: Object.fromEntries(Object.entries(p.changes).filter(([name]) => !names.includes(name))) }))
  }
  // In a session these come from the game, so that a change in the chat shows up too.
  const changes = usableChanges(isLive ? session.changes : activeChanges(plan, rated, settings), mode.settings)
  const base = (name: string) => baseValue(name, mode.settings, preset)
  const valueOf = (name: string) => changes[name] ?? base(name)
  const changed = settings.filter(s => s.name in changes)
  const difficult = changed.filter(s => s.affectsDifficulty)

  // Turning it off goes back to normal, unless that is endless too.
  const stay = () => session?.values.repeatCount !== '0' ? api.repeat(0)
    : session.changes.repeatCount === '0' && baseValue('repeatCount', mode.settings, preset) !== '0' ? api.reset('repeatCount') : api.repeat(1)

  const problem = map === '' ? 'Choose a map at the top right.' : arenas.length > 0 ? null
    : sets.length === 0 ? `There are no ${mode.name} arenas for ${mapName(map)}.` : 'Choose at least one arena.'
  const other = session && !isLive ? modes.find(m => m.id === session.mode)?.name ?? session.mode : undefined

  return (
    <div className="practice">
      <div className="intro">
        <button className="link" onClick={() => setPicking(true)}>All modes</button>
        <h1>{mode.name}</h1>
        <p className="quiet">{mode.description}</p>
      </div>
      <section className="play" aria-label="Session">
        {isLive
          ? <>
              <div className="now">
                <small>Now playing</small>
                <strong>{current?.name ?? 'Getting ready…'}</strong>
              </div>
              <div className="now score">
                <small>This session</small>
                <strong>{session.reps === 0 ? 'No reps yet' : `${session.won} of ${session.reps} won`}</strong>
              </div>
              <div className="actions">
                <button onClick={() => act(() => api.practice('prev'))}>Previous arena</button>
                <button onClick={() => act(() => api.practice('next'))}>Next arena</button>
                <button onClick={() => act(() => api.practice('restart'))}>Restart rep</button>
                <button aria-pressed={session.values.repeatCount === '0'} onClick={() => act(stay)}>Stay on this arena</button>
                <button className="stop" onClick={() => act(() => api.practice('stop'))}>Stop practice</button>
              </div>
            </>
          : waiting === mode.id ? step
          : <>
              <div className="now">
                <small>{other ? `${other} is running` : 'Not running'}</small>
                <strong>{problem ?? `${arenas.length} ${arenas.length === 1 ? 'arena' : 'arenas'} chosen`}</strong>
              </div>
              <button className="main big" disabled={problem !== null || blocked} onClick={() => play(mode)}>{other ? `Switch to ${mode.name}` : `Start ${mode.name}`}</button>
            </>}
      </section>
      <section aria-label="Arenas" className="arenas">
        {isLive && !same && (
          <div className="row pending">
            <span>{problem ?? 'You chose other arenas than the ones you play now.'}</span>
            <button className="main" disabled={problem !== null} onClick={() => start(mode)}>Play these arenas</button>
          </div>
        )}
        {sets.length === 0 && map !== '' && (
          <div className="none">
            <p>There are no {mode.name} arenas for {mapName(map)} yet. Make your own, import some in the arena editor, or choose another map at the top.</p>
            <button className="main" onClick={() => onMake(map, mode.id)}>Make arenas for {mapName(map)}</button>
          </div>
        )}
        {sets.length > 0 && (
          <div className="about">
            <p className="quiet">Each arena is one situation on the map. You play the ticked ones{valueOf('shuffleArenas') === 'true' ? ' in random order' : ' one after the other'}. <button className="link" onClick={onEditor}>Make or change arenas</button></p>
            <ul className="legend" aria-label="Colours on the pictures">
              <li className="you">You</li><li className="bot">Bot</li>{mode.id === 'clear' && <li className="way">Route</li>}
            </ul>
          </div>
        )}
        {sets.map(set => (
          <ArenaGroup key={set.id} set={set} map={ground} picked={picked} results={live.results} now={isLive && current?.set === set.id ? current.id : undefined}
            onToggle={keys => setPlan(p => toggle({ ...p, mode: mode.id }, sets, keys))} />
        ))}
      </section>
      <section aria-label="Difficulty" className="side">
        <h2>{rated ? 'My rating' : 'Custom difficulty'}</h2>
        {rated
          ? <RatingPanel mode={mode.name} rating={ratingOf(ratings, mode.id)} blocked={difficult.map(s => s.label.toLowerCase())} onFair={() => setRated(true)} />
          : <p className="quiet">{preset?.name ?? 'Your own values'}{difficult.length > 0 && `, with ${difficult.length} ${difficult.length === 1 ? 'change' : 'changes'}`}. These reps do not change your rating.</p>}
        <details className="advanced">
          <summary>All settings{changed.length > 0 && <span className="badge">{changed.length} changed</span>}</summary>
          <SettingsPanel settings={settings} weapons={weapons} defaults={mode.settings} presets={presets} preset={preset}
            canRate={ratings !== undefined} rated={rated} changes={changes}
            base={base} onRated={setRated} onChange={setChange} onPreset={setLevel} onReset={undo} />
        </details>
      </section>
    </div>
  )
}

function ArenaGroup({ set, map, picked, results, now, onToggle }: { set: ArenaSet; map?: MapInfo; picked: Set<string>; results: Record<string, ArenaResults>; now?: string; onToggle(keys: string[]): void }) {
  const keys = set.arenas.map(a => key(set.id, a.id))
  const all = keys.every(k => picked.has(k))
  return (
    <div className="group">
      <div className="row">
        <h2>{set.name}</h2>
        <button className="link" onClick={() => onToggle(keys)}>{all ? 'Choose none' : 'Choose all'}</button>
      </div>
      <ul>
        {set.arenas.map((a, i) => {
          const result = resultText(results[keys[i]!])
          return (
            <li key={a.id}>
              <label className={now === a.id ? 'arena current' : 'arena'} title={result.long}>
                <ArenaPreview arena={a} map={map} />
                <input type="checkbox" checked={picked.has(keys[i]!)} onChange={() => onToggle([keys[i]!])} />
                <span>{a.name}</span>
                <small>{result.short}</small>
              </label>
            </li>
          )
        })}
      </ul>
    </div>
  )
}
