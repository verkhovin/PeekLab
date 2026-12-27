import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { api, type EditorFile, type EditorIssue, type MapInfo, type Mode, type Setting } from '../api'
import type { Act } from '../App'
import { Dialog } from '../Dialog'
import { mapName } from '../plan'
import { Field } from '../SettingsPanel'
import { ItemPanel, TextField } from './ItemPanel'
import { MapView, type MapHandle, type Tool } from './MapView'
import { allRefs, copyOf, describe, edit, freeName, itemAt, kindName, look, paste, redo, remove, same, splitStarts, start, toId, toJson, toMark, undo, type Arena, type Clip, type History, type Kind, type Ref, type SetFile } from './model'
import { Surface } from './surface'

interface Props {
  file: EditorFile
  modes: Mode[]
  settings: Setting[]
  weapons: string[]
  /** Shortcuts only work while the editor is on the screen. */
  visible: boolean
  act: Act
  say(text: string, bad?: boolean): void
  onClose(): void
}

/** Stays when another arena or set is opened. */
let clipboard: Clip = []

const hints: Record<Tool, string> = {
  select: 'Drag to move. Click an empty place and drag to move the map. The wheel zooms.',
  spawn: 'Click where the player starts. Keep the button down and drag to turn the view.',
  bot: 'Click where a bot stands. Keep the button down and drag to turn it.',
  zone: 'Click the places that the player walks through, in order. Drag to set the size.',
}
const keys: Record<string, Tool> = { v: 'select', p: 'spawn', b: 'bot', r: 'zone' }

/** Loads the map first. */
export function Editor(props: Props) {
  const id = (props.file.json as SetFile).map
  const [map, setMap] = useState<MapInfo>()
  const [problem, setProblem] = useState('')
  useEffect(() => { api.map(id).then(setMap, (e: unknown) => setProblem(e instanceof Error ? e.message : String(e))) }, [id])
  if (!map) return <div className="blank"><p>{problem || `Reading ${mapName(id)} from your CS2 files…`}</p>{problem && <button onClick={props.onClose}>Back to the Library</button>}</div>
  return <Loaded {...props} map={map} />
}

function Loaded({ file, map, modes, settings, weapons, visible, act, say, onClose }: Props & { map: MapInfo }) {
  const surface = useMemo(() => new Surface(map), [map])
  const [history, setHistory] = useState<History>(() => start(file.json as SetFile))
  const { set, arena: arenaIndex, refs: selected } = history.now
  const arena = set.arenas[arenaIndex] ?? set.arenas[0]!
  const refs = useMemo(() => selected.filter(r => itemAt(arena, r)), [selected, arena])
  const [tool, setTool] = useState<Tool>(() => allRefs(arena).length === 0 ? 'spawn' : 'select')
  const [floor, setFloor] = useState(() => { const first = allRefs(arena)[0]; return first ? surface.floorOf(itemAt(arena, first)!.pos[2]) : 0 })
  const [asking, setAsking] = useState<'discard' | 'arena'>()
  const view = useRef<MapHandle>(null)
  const { issues, status, saved, untouched, save, flush } = useDraft(file, set, act)
  const marks = useMemo(() => issues.map(toMark), [issues])
  const mode = modes.find(m => m.id === set.mode)

  const change = useCallback((next: Arena, items?: Ref[], gesture?: string) => setHistory(h => edit(h, {
    ...h.now, refs: items ?? h.now.refs, set: { ...h.now.set, arenas: h.now.set.arenas.map((a, i) => i === h.now.arena ? next : a) },
  }, gesture)), [])
  const changeSet = (fields: Partial<SetFile>, index = arenaIndex) => setHistory(h => edit(h, { refs: [], arena: index, set: { ...h.now.set, ...fields } }))
  const select = useCallback((items: Ref[]) => setHistory(h => look(h, { refs: items })), [])

  const openArena = (index: number) => {
    setHistory(h => look(h, { arena: index, refs: [] }))
    const next = set.arenas[index], first = next && allRefs(next)[0]
    if (first) setFloor(surface.floorOf(itemAt(next, first)!.pos[2]))
    if (next) setTool(first ? 'select' : 'spawn')
  }
  const addArena = (from?: Arena) => {
    const id = freeName(from?.id ?? 'arena-1', set.arenas.map(a => a.id))
    const added: Arena = from ? { ...structuredClone(from), id, name: `${from.name} (copy)` }
      : { id, name: `Arena ${set.arenas.length + 1}`, playerSpawns: [], botSpots: [], route: [], overrides: {} }
    changeSet({ arenas: [...set.arenas, added] }, set.arenas.length)
    setTool(from ? 'select' : 'spawn')
  }
  const split = () => {
    const parts = splitStarts(arena, set.arenas.map(a => a.id))
    changeSet({ arenas: set.arenas.flatMap(a => a === arena ? parts : [a]) })
    say(`Made ${parts.length} arenas, one for each start. Now each can have its own bots.`)
  }
  const renameArena = (name: string) => {
    if (name === '') return say('An arena needs a name.', true)
    // The ID only follows while it is a made-up one, because ratings and saved choices use it.
    const others = set.arenas.filter(a => a !== arena).map(a => a.id)
    const id = /^arena-\d+$/.test(arena.id) && toId(name) ? freeName(toId(name), others) : arena.id
    change({ ...arena, name, id }, [])
  }

  const jump = (index: number, ref?: Ref) => {
    if (index !== arenaIndex) openArena(index)
    if (!ref) return
    setHistory(h => look(h, { arena: index, refs: [ref] }))
    const item = itemAt(set.arenas[index]!, ref)
    if (item) setFloor(surface.floorOf(item.pos[2]))
    if (index === arenaIndex) view.current?.reveal(ref)
  }

  const copy = () => { if (refs.length > 0) { clipboard = copyOf(arena, refs); say(refs.length === 1 ? 'Copied.' : `Copied ${refs.length} items.`) } }
  const cut = () => { if (refs.length > 0) { clipboard = copyOf(arena, refs); drop() } }
  const drop = () => { if (refs.length > 0) change(remove(arena, refs), []) }
  const put = () => {
    const clip = set.mode === 'clear' ? clipboard : clipboard.filter(c => c.kind !== 'zone')
    if (clip.length === 0) return
    const [x, y] = view.current!.target()
    const pasted = paste(arena, clip, x, y, surface)
    if (!pasted) return say('Nobody can stand at one of these places. Point at another part of the map and paste again.', true)
    change(pasted.arena, pasted.refs)
    setTool('select')
  }

  const press = (e: KeyboardEvent) => {
    if (!visible || document.querySelector('dialog[open]') || (e.target instanceof HTMLElement && e.target.closest('input:not([type=checkbox]), select, textarea'))) return
    const key = e.key.toLowerCase()
    const run = (action: () => void) => { e.preventDefault(); action() }
    if (e.ctrlKey || e.metaKey) {
      if (e.altKey) return
      if (key === 'z') run(() => setHistory(e.shiftKey ? redo : undo))
      else if (key === 'y') run(() => setHistory(redo))
      else if (key === 's') run(() => void save())
      // Text that the user selected on the page is copied as usual.
      else if (key === 'c' && refs.length > 0 && !getSelection()?.toString()) run(copy)
      else if (key === 'x' && refs.length > 0) run(cut)
      else if (key === 'v') run(put)
      else if (key === 'a') run(() => select(allRefs(arena)))
    }
    else if (key === 'delete' || key === 'backspace') run(drop)
    else if (key === 'escape') { if (tool === 'select') select([]); else setTool('select') }
    else if (keys[key] && !e.altKey && (key !== 'r' || set.mode === 'clear')) run(() => setTool(keys[key]!))
  }
  const latest = useRef(press)
  latest.current = press
  useEffect(() => {
    const listener = (e: KeyboardEvent) => latest.current(e)
    window.addEventListener('keydown', listener)
    return () => window.removeEventListener('keydown', listener)
  }, [])

  const tools: Tool[] = ['select', 'spawn', 'bot', ...set.mode === 'clear' ? ['zone' as const] : []]
  const story = describe(arena, set.mode, mode?.settings ?? {})
  const errors = marks.filter(m => m.isError)
  const single = refs.length === 1 ? refs[0]! : undefined

  return (
    <div className="editor">
      <div className="bar">
        <button onClick={async () => { if (await flush()) onClose(); else say('Your last change is not kept yet, because PeekLab does not answer.', true) }}>Back</button>
        <div className="title"><strong>{set.name}</strong><small>{mode?.name ?? set.mode} on {mapName(set.map)}</small></div>
        <button disabled={history.past.length === 0} onClick={() => setHistory(undo)} title="Ctrl+Z">Undo</button>
        <button disabled={history.future.length === 0} onClick={() => setHistory(redo)} title="Ctrl+Y">Redo</button>
        <span className="grow" />
        <small role="status">{status}</small>
        {!saved && !untouched && <button className="link" onClick={() => setAsking('discard')}>Discard</button>}
        <button className="main" disabled={errors.length > 0 || saved} title={errors.length > 0 ? 'Fix the problems first' : 'Ctrl+S'} onClick={() => void save()}>Save to Library</button>
      </div>

      <div className="tools" role="toolbar" aria-label="Tools">
        {tools.map(t => (
          <button key={t} aria-pressed={tool === t} onClick={() => setTool(t)}>
            {t === 'select' ? 'Select' : kindName[t]}<kbd>{Object.keys(keys).find(k => keys[k] === t)!.toUpperCase()}</kbd>
          </button>
        ))}
        <small>{hints[tool]}</small>
        {map.floors.length > 1 && (
          <span className="choice" role="group" aria-label="Level">
            {map.floors.map((f, i) => <button key={i} aria-pressed={floor === i} onClick={() => setFloor(i)}>{f.name === '' ? 'Main level' : `${f.name[0]!.toUpperCase()}${f.name.slice(1)} level`}</button>)}
          </span>
        )}
      </div>

      <MapView ref={view} map={map} surface={surface} arena={arena} arenaKey={`${arenaIndex}`} refs={refs} floor={floor} tool={tool}
        marks={marks.filter(m => m.arena === arenaIndex)} onSelect={select} onChange={change} onRefuse={text => say(text, true)}
        onPlaced={(kind: Kind) => { if (kind === 'spawn') setTool((arena.botSpots ?? []).length === 0 ? 'bot' : 'select') }} />

      <aside aria-label="Details">
        {refs.length > 0 ? (
          <>
            {single
              ? <ItemPanel key={`${single.kind}${single.index}`} mode={set.mode} arena={arena} item={single} surface={surface} marks={marks.filter(m => m.arena === arenaIndex && m.ref && same(m.ref, single))}
                  onChange={change} onSay={text => say(text, true)} />
              : <h2>{refs.length} items</h2>}
            <div className="actions left">
              <button onClick={copy} title="Ctrl+C">Copy</button>
              <button onClick={drop} title="Delete">Delete</button>
              <button onClick={() => select([])}>Done</button>
            </div>
          </>
        ) : (
          <>
            {marks.length > 0 && (
              <section>
                <h2>{errors.length > 0 ? 'Before you can save' : 'Good to know'}</h2>
                <ul className="todo">
                  {marks.map((m, i) => (
                    <li key={i} className={m.isError ? 'error' : ''}>
                      {m.arena === undefined ? m.text : <button className="link" onClick={() => jump(m.arena!, m.ref)}>{set.arenas.length > 1 ? `${set.arenas[m.arena]?.name || `Arena ${m.arena + 1}`}: ` : ''}{m.text}</button>}
                    </li>
                  ))}
                </ul>
              </section>
            )}
            <section>
              <h2>Arenas</h2>
              <ul className="tabs">
                {set.arenas.map((a, i) => <li key={i}><button aria-pressed={i === arenaIndex} onClick={() => openArena(i)}>{a.name}<small>{a.botSpots?.length ?? 0} {a.botSpots?.length === 1 ? 'bot' : 'bots'}</small></button></li>)}
              </ul>
              <div className="actions left">
                <button onClick={() => addArena()}>New arena</button>
                <button onClick={() => addArena(arena)}>Duplicate</button>
                {set.arenas.length > 1 && <button onClick={() => setAsking('arena')}>Delete</button>}
              </div>
            </section>
            <section>
              <h2>This arena</h2>
              <TextField label="Name" value={arena.name} onChange={renameArena} />
              {story.length > 0 && <><h3>What happens in a rep</h3>{story.map(line => <p key={line} className="quiet">{line}</p>)}</>}
              {(arena.playerSpawns?.length ?? 0) > 1 && <div className="actions left"><button onClick={split}>Make one arena per start</button></div>}
              <Overrides arena={arena} mode={mode} settings={settings} weapons={weapons} onChange={overrides => change({ ...arena, overrides }, [])} />
            </section>
            <section>
              <h2>The whole set</h2>
              <TextField label="Name" value={set.name} onChange={name => name === '' ? say('The set needs a name.', true) : changeSet({ name })} />
              <TextField label="Author" value={set.author ?? ''} onChange={author => changeSet({ author })} />
            </section>
          </>
        )}
      </aside>

      {asking === 'discard' && (
        <Dialog title="Discard your changes?" onClose={() => setAsking(undefined)}>
          <p>Everything since the last time you saved is lost. This cannot be undone.</p>
          <div className="actions">
            <button onClick={() => setAsking(undefined)}>Keep them</button>
            <button className="stop" onClick={async () => { if (await flush() && await act(() => api.discardDraft(set.id), 'Discarded.')) onClose() }}>Discard</button>
          </div>
        </Dialog>
      )}
      {asking === 'arena' && (
        <Dialog title={`Delete ${arena.name}?`} onClose={() => setAsking(undefined)}>
          <p>You can get it back with Undo while the editor is open.</p>
          <div className="actions">
            <button onClick={() => setAsking(undefined)}>Keep it</button>
            <button className="stop" onClick={() => { changeSet({ arenas: set.arenas.filter(a => a !== arena) }, Math.max(0, arenaIndex - 1)); setAsking(undefined) }}>Delete</button>
          </div>
        </Dialog>
      )}
    </div>
  )
}

/** Keeps every change as a draft. Only one request at a time, so that an old one never comes last. */
function useDraft(file: EditorFile, set: SetFile, act: Act) {
  const [issues, setIssues] = useState<EditorIssue[]>(file.issues)
  const [kept, setKept] = useState(set)
  const [savedSet, setSavedSet] = useState<SetFile | undefined>(file.isDraft || file.copyOf ? undefined : set)
  const [didSave, setDidSave] = useState(false)
  const [failed, setFailed] = useState('')
  const latest = useRef({ set, kept })
  latest.current = { set, kept }
  const queue = useRef<Promise<unknown>>(Promise.resolve())

  const keep = useCallback((leaving = false): Promise<boolean> => {
    const run = async () => {
      const now = latest.current.set
      if (now === latest.current.kept) return true
      try {
        const found = await api.keepDraft(JSON.stringify(now), leaving)
        latest.current.kept = now
        setKept(now); setIssues(found); setFailed('')
        return true
      } catch (e) {
        setFailed(e instanceof Error ? e.message : String(e))
        return false
      }
    }
    // The browser does not wait for the queue when the page closes.
    const result = leaving ? run() : queue.current.then(run)
    queue.current = result
    return result
  }, [])

  useEffect(() => {
    if (set === kept) return
    const timer = setTimeout(() => void keep(), 300)
    return () => clearTimeout(timer)
  }, [set, kept, keep])
  // Tries again by itself, for example after PeekLab was started again.
  useEffect(() => {
    if (!failed) return
    const timer = setInterval(() => void keep(), 3000)
    return () => clearInterval(timer)
  }, [failed, keep])
  useEffect(() => {
    const leave = () => void keep(true)
    const warn = (e: BeforeUnloadEvent) => { if (failed && latest.current.set !== latest.current.kept) e.preventDefault() }
    window.addEventListener('pagehide', leave)
    window.addEventListener('beforeunload', warn)
    return () => { window.removeEventListener('pagehide', leave); window.removeEventListener('beforeunload', warn) }
  }, [keep, failed])

  const save = async () => {
    // First as a draft, so that nothing is lost when saving does not work.
    if (!await keep()) return
    const now = latest.current.set
    const result = queue.current.then(() => act(() => api.saveArenas(JSON.stringify(now)), 'Saved. You can choose it on the Practice page.'))
    queue.current = result
    if (await result) { setSavedSet(now); setDidSave(true) }
  }

  const saved = set === savedSet
  // A copy or a new set only becomes a draft with the first change.
  const untouched = !file.isDraft && set === file.json && !didSave
  const status = failed ? `Not kept yet. ${failed}` : set !== kept ? 'Keeping…' : untouched ? 'No changes yet' : saved ? 'Saved' : 'Draft kept'
  return { issues, status, saved, untouched, save, flush: () => keep() }
}

function Overrides({ arena, mode, settings, weapons, onChange }: { arena: Arena; mode?: Mode; settings: Setting[]; weapons: string[]; onChange(overrides: Record<string, unknown>): void }) {
  const now = arena.overrides ?? {}
  const used = settings.filter(s => mode ? s.name in mode.settings : true)
  const unset = used.filter(s => !(s.name in now))
  return (
    <>
      <h3>Settings that this arena changes</h3>
      {settings.filter(s => s.name in now).map(s => (
        <Field key={s.name} setting={s} weapons={weapons} value={String(now[s.name])} changed onChange={value => onChange({ ...now, [s.name]: toJson(s, value) })}
          onReset={() => onChange(Object.fromEntries(Object.entries(now).filter(([name]) => name !== s.name)))} />
      ))}
      {mode && unset.length > 0 && (
        <select value="" aria-label="Add a setting" onChange={e => { const s = settings.find(x => x.name === e.target.value); if (s) onChange({ ...now, [s.name]: toJson(s, mode.settings[s.name]!) }) }}>
          <option value="">Add a setting…</option>
          {unset.map(s => <option key={s.name} value={s.name}>{s.label}</option>)}
        </select>
      )}
    </>
  )
}
