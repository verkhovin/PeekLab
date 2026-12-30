import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { api, listen, Problem, type EditorFile, type Library, type Live, type Mode, type Setting } from './api'
import { Editor } from './editor/Editor'
import { Logo } from './Logo'
import { LibraryPage } from './LibraryPage'
import { Menu } from './Menu'
import { isOff, mapName, mapOf } from './plan'
import { Practice } from './Practice'
import { ServerBar } from './ServerBar'
import { SetupPage } from './SetupPage'
import { ImportDialog, type ImportFile } from './ImportDialog'

/** Runs an action, and shows its problem to the user when it fails. */
export type Act = (action: () => Promise<unknown>, done?: string) => Promise<boolean>

/** The modes of PeekLab and of the server. Those of mods are remembered, so that the arena editor can name them while the server is off. */
function useModes(live: Live | undefined, own: Mode[]): Mode[] {
  const [modes, setModes] = useState<Mode[]>(() => {
    try { return JSON.parse(localStorage.getItem('peeklab.modes') ?? '[]') as Mode[] } catch { return [] }
  })
  const text = live?.game && JSON.stringify(live.game.modes)
  useEffect(() => {
    if (!text) return
    localStorage.setItem('peeklab.modes', text)
    setModes(JSON.parse(text) as Mode[])
  }, [text])
  return useMemo(() => [...own, ...modes.filter(m => !own.some(o => o.id === m.id))], [own, modes])
}

const noModes: Mode[] = []

export function App() {
  const [live, setLive] = useState<Live>()
  const [lost, setLost] = useState(false)
  /** Closing: the user pressed the button, and PeekLab still has to end. */
  const [closed, setClosed] = useState<'no' | 'closing' | 'closed'>('no')
  const [library, setLibrary] = useState<Library>()
  const [fixed, setFixed] = useState<{ settings: Setting[]; weapons: string[]; modes: Mode[] }>()
  const [editing, setEditing] = useState<EditorFile>()
  const [page, setPage] = useState<'practice' | 'library'>('practice')
  const [mapChoice, setMapChoice] = useState(() => localStorage.getItem('peeklab.map') ?? 'de_mirage')
  const [note, setNote] = useState<{ text: string; bad: boolean }>()
  const [incoming, setIncoming] = useState<ImportFile>()
  const [guide, setGuide] = useState(() => localStorage.getItem('peeklab.guide') !== 'hidden')
  const [dragging, setDragging] = useState(false)
  /** Goes up when the menu asks for the guide, so that Practice goes back to its first page. */
  const [guideCalls, setGuideCalls] = useState(0)
  const timer = useRef<number>(undefined)
  const version = useRef<string>(undefined)
  const modes = useModes(live, fixed?.modes ?? noModes)

  const show = useCallback((text: string, bad: boolean, long = bad) => {
    setNote({ text, bad })
    clearTimeout(timer.current)
    timer.current = window.setTimeout(() => setNote(undefined), long ? 9000 : 3500)
  }, [])

  const say = useCallback((text: string, bad = false) => show(text, bad, false), [show])

  const act = useCallback<Act>(async (action, done) => {
    try {
      await action()
      if (done) show(done, false)
      return true
    } catch (e) {
      show(e instanceof Problem ? e.message : `Something went wrong: ${String(e)}`, true)
      return false
    }
  }, [show])

  useEffect(() => {
    const loadLibrary = () => void act(async () => setLibrary(await api.library()))
    loadLibrary()
    void act(async () => {
      const [settings, weapons, modes] = await Promise.all([api.settings(), api.weapons(), api.modes()])
      setFixed({ settings, weapons, modes })
    })
    return listen({
      // It can be started again while this tab is still open.
      state: state => {
        // After an update this is still the page of the old version.
        if (version.current && version.current !== state.version) { location.reload(); return }
        version.current = state.version
        setLive(state)
        setLost(false)
        setClosed(c => c === 'closed' ? 'no' : c)
      },
      library: loadLibrary,
      lost: () => { setLost(true); setClosed(c => c === 'closing' ? 'closed' : c) },
    })
  }, [act])

  const open = useCallback((file: File | undefined) => {
    if (!file) return
    void act(async () => {
      const text = await file.text()
      setIncoming({ file: file.name, text, check: await api.check(file.name, text) })
    })
  }, [act])

  // A pack can be dropped anywhere on the page.
  useEffect(() => {
    const hasFile = (e: DragEvent) => e.dataTransfer?.types.includes('Files') ?? false
    const over = (e: DragEvent) => { if (hasFile(e)) { e.preventDefault(); setDragging(true) } }
    const leave = (e: DragEvent) => { if (!e.relatedTarget) setDragging(false) }
    const drop = (e: DragEvent) => {
      if (!hasFile(e)) return
      e.preventDefault()
      setDragging(false)
      open(e.dataTransfer?.files[0])
    }
    window.addEventListener('dragover', over)
    window.addEventListener('dragleave', leave)
    window.addEventListener('drop', drop)
    return () => {
      window.removeEventListener('dragover', over)
      window.removeEventListener('dragleave', leave)
      window.removeEventListener('drop', drop)
    }
  }, [open])

  /** Opens the editor with an empty set. */
  const make = (map: string, mode: string) => void act(async () => {
    const name = `My ${mapName(map)} ${modes.find(m => m.id === mode)?.name ?? ''} arenas`
    setEditing(await api.newArenas(map, mode, name, localStorage.getItem('peeklab.author') ?? ''))
    setPage('library')
  })

  if (closed !== 'no') {
    return <main className="blank"><h1>PeekLab is closed</h1><p>You can close this tab. To play again, start PeekLab.exe.</p></main>
  }
  if (!live || !library || !fixed) {
    return <main className="blank"><p>{note?.bad ? note.text : lost ? 'PeekLab is not running. Start it again, and this page comes back by itself.' : 'Loading…'}</p></main>
  }

  const map = mapOf(live.server, mapChoice)
  const settingUp = !!live.setup
  const quit = async () => {
    if (!isOff(live.server) && !confirm('Quit PeekLab? This also stops the practice server.')) return
    // The editor keeps the last change a moment after it was made.
    await new Promise(done => setTimeout(done, 500))
    if (!await act(() => api.quit())) return
    setClosed('closing')
    // Browsers allow this only for some tabs. Otherwise the text stays.
    window.close()
  }
  const showGuide = (on: boolean) => {
    setGuide(on)
    localStorage.setItem('peeklab.guide', on ? 'shown' : 'hidden')
  }
  const chooseMap = (next: string) => {
    setMapChoice(next)
    localStorage.setItem('peeklab.map', next)
  }

  return (
    <>
      <header className="top">
        <Logo />
        <nav hidden={settingUp}>
          <button className="tab" aria-current={page === 'practice' ? 'page' : undefined} onClick={() => setPage('practice')}>Practice</button>
          <button className="tab" aria-current={page === 'library' ? 'page' : undefined} onClick={() => setPage('library')}>Arena editor</button>
        </nav>
        {!settingUp && <ServerBar server={live.server} game={live.game} sets={library.sets} map={map} onMap={chooseMap} act={act} />}
        <Menu disabled={lost} onGuide={settingUp ? undefined : () => { showGuide(true); setPage('practice'); setGuideCalls(n => n + 1) }} onQuit={() => void quit()} />
      </header>
      {lost && live.setup?.status !== 'restarting' && <p className="banner" role="alert">PeekLab is not running any more. Start it again, and this page comes back by itself.</p>}
      {live.server.status === 'failed' && !lost && !settingUp && (
        <p className="banner" role="alert">{live.server.problem} <span className="quiet">Server log: {live.server.logPath}</span> <button onClick={() => act(() => api.repair())}>Repair</button></p>
      )}
      {live.setup && <SetupPage setup={live.setup} act={act} />}
      {/* Both pages stay alive, so that nothing is lost when switching. */}
      <main hidden={settingUp || page !== 'practice'}><Practice live={live} map={map} modes={modes} library={library} settings={fixed.settings} weapons={fixed.weapons} act={act} onMake={make}
        guide={guide} guideCalls={guideCalls} onHideGuide={() => showGuide(false)} onEditor={() => setPage('library')} /></main>
      <main hidden={settingUp || page !== 'library' || !!editing}><LibraryPage library={library} modes={modes} maps={live.server.maps} act={act} onFile={open} onEdit={setEditing} /></main>
      {editing && (
        <main className="editing" hidden={settingUp || page !== 'library'}>
          <Editor key={(editing.json as { id: string }).id} file={editing} modes={modes} settings={fixed.settings} weapons={fixed.weapons} visible={page === 'library' && !settingUp} act={act} say={say} onClose={() => setEditing(undefined)} />
        </main>
      )}
      {dragging && <div className="drop">Drop to look inside. Nothing is added yet.</div>}
      {incoming && <ImportDialog {...incoming} act={act} onClose={() => setIncoming(undefined)} />}
      <div className="notes" role="status">{note && <p className={note.bad ? 'note bad' : 'note'}>{note.text}</p>}</div>
    </>
  )
}
