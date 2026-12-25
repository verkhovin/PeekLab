import { useCallback, useEffect, useRef, useState } from 'react'
import { api, listen, Problem, type Library, type Live, type Mode, type Setting } from './api'
import { LibraryPage } from './LibraryPage'
import { Practice } from './Practice'
import { ServerBar } from './ServerBar'
import { ImportDialog, type ImportFile } from './ImportDialog'

/** Runs an action, and shows its problem to the user when it fails. */
export type Act = (action: () => Promise<unknown>, done?: string) => Promise<boolean>

/** The modes of the server. Remembered, so that the Library can name them while the server is off. */
function useModes(live: Live | undefined): Mode[] {
  const [modes, setModes] = useState<Mode[]>(() => {
    try { return JSON.parse(localStorage.getItem('peeklab.modes') ?? '[]') as Mode[] } catch { return [] }
  })
  const text = live?.game && JSON.stringify(live.game.modes)
  useEffect(() => {
    if (!text) return
    localStorage.setItem('peeklab.modes', text)
    setModes(JSON.parse(text) as Mode[])
  }, [text])
  return modes
}

export function App() {
  const [live, setLive] = useState<Live>()
  const [lost, setLost] = useState(false)
  const [library, setLibrary] = useState<Library>()
  const [fixed, setFixed] = useState<{ settings: Setting[]; weapons: string[] }>()
  const [page, setPage] = useState<'practice' | 'library'>('practice')
  const [note, setNote] = useState<{ text: string; bad: boolean }>()
  const [incoming, setIncoming] = useState<ImportFile>()
  const [dragging, setDragging] = useState(false)
  const timer = useRef<number>(undefined)
  const modes = useModes(live)

  const show = useCallback((text: string, bad: boolean) => {
    setNote({ text, bad })
    clearTimeout(timer.current)
    timer.current = window.setTimeout(() => setNote(undefined), bad ? 9000 : 3500)
  }, [])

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
      const [settings, weapons] = await Promise.all([api.settings(), api.weapons()])
      setFixed({ settings, weapons })
    })
    return listen({
      state: state => { setLive(state); setLost(false) },
      library: loadLibrary,
      lost: () => setLost(true),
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

  if (!live || !library || !fixed) {
    return <main className="blank"><p>{note?.bad ? note.text : lost ? 'PeekLab is not running. Start it again, and this page comes back by itself.' : 'Loading…'}</p></main>
  }

  return (
    <>
      <header className="top">
        <div className="brand"><img src="/icon.svg" alt="" width="26" height="26" />PeekLab</div>
        <nav>
          <button className="tab" aria-current={page === 'practice' ? 'page' : undefined} onClick={() => setPage('practice')}>Practice</button>
          <button className="tab" aria-current={page === 'library' ? 'page' : undefined} onClick={() => setPage('library')}>Library</button>
        </nav>
        <ServerBar server={live.server} game={live.game} act={act} />
      </header>
      {lost && <p className="banner" role="alert">PeekLab is not running any more. Start it again, and this page comes back by itself.</p>}
      {live.server.status === 'failed' && !lost && (
        <p className="banner" role="alert">{live.server.problem} <span className="quiet">Server log: {live.server.logPath}</span></p>
      )}
      {/* Both pages stay alive, so that nothing is lost when switching. */}
      <main hidden={page !== 'practice'}><Practice live={live} library={library} {...fixed} act={act} /></main>
      <main hidden={page !== 'library'}><LibraryPage library={library} modes={modes} act={act} onFile={open} /></main>
      {dragging && <div className="drop">Drop to look inside. Nothing is added yet.</div>}
      {incoming && <ImportDialog {...incoming} act={act} onClose={() => setIncoming(undefined)} />}
      <div className="notes" role="status">{note && <p className={note.bad ? 'note bad' : 'note'}>{note.text}</p>}</div>
    </>
  )
}
