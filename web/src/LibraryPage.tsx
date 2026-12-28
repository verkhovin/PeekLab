import { useRef, useState } from 'react'
import { api, type ArenaSet, type ContentRef, type Draft, type EditorFile, type Library, type Mode } from './api'
import type { Act } from './App'
import { Dialog } from './Dialog'
import { NewArenas } from './editor/NewArenas'
import { byMode, mapName } from './plan'

interface Row extends ContentRef { name: string; about: string; builtIn: boolean; canEdit?: boolean }

const idOf = (r: ContentRef) => `${r.kind}/${r.id}`

interface Props {
  library: Library
  modes: Mode[]
  maps: string[]
  act: Act
  onFile(file: File | undefined): void
  onEdit(file: EditorFile): void
}

export function LibraryPage({ library, modes, maps, act, onFile, onEdit }: Props) {
  const [picked, setPicked] = useState<string[]>([])
  const [exporting, setExporting] = useState(false)
  const [deleting, setDeleting] = useState<Row>()
  const [creating, setCreating] = useState<{ mode?: string }>()
  const [discarding, setDiscarding] = useState<Draft>()
  const picker = useRef<HTMLInputElement>(null)
  const modeName = (id: string) => modes.find(m => m.id === id)?.name ?? id

  const rowOf = (s: ArenaSet): Row => ({
    kind: 'arenaSet', id: s.id, name: s.name, builtIn: s.builtIn, canEdit: s.canEdit,
    // Without what the name and the badge of a built-in set say already.
    about: [s.name !== mapName(s.map) && mapName(s.map), `${s.arenas.length} ${s.arenas.length === 1 ? 'arena' : 'arenas'}`, !s.builtIn && s.author && `by ${s.author}`].filter(Boolean).join(', '),
  })
  const groups = byMode(library.sets, modes)
  const presets: Row[] = library.presets.map(p => ({
    kind: 'preset', id: p.id, name: p.name, builtIn: p.builtIn,
    about: `${p.mode ? modeName(p.mode) : 'All modes'}, ${Object.keys(p.settings).length} settings`,
  }))
  // Something that was deleted in the meantime does not count.
  const items = [...groups.flatMap(g => g.sets.map(rowOf)), ...presets].filter(r => picked.includes(idOf(r)))

  const edit = (id: string) => act(async () => onEdit(await api.openArenas(id)))
  const drafts = library.drafts.filter(d => d.isNew)

  const rowsOf = (rows: Row[]) => (
    <ul className="items">
      {rows.map(r => (
        <li key={idOf(r)}>
          <label>
            <input type="checkbox" checked={picked.includes(idOf(r))} onChange={() => setPicked(p => p.includes(idOf(r)) ? p.filter(x => x !== idOf(r)) : [...p, idOf(r)])} />
            <div><strong>{r.name}</strong><small>{r.about}</small></div>
          </label>
          {r.builtIn && <span className="badge">Built in</span>}
          {library.drafts.some(d => !d.isNew && r.kind === 'arenaSet' && d.id === r.id) && <span className="badge">Unsaved changes</span>}
          {r.kind === 'arenaSet' && <button onClick={() => edit(r.id)}>{r.canEdit ? 'Edit' : 'Edit a copy'}</button>}
          {/* Edit a copy does the same. */}
          {(r.kind === 'preset' || r.canEdit) && <button onClick={() => act(() => api.copy({ kind: r.kind, id: r.id }), 'Copied.')}>Copy</button>}
          {!r.builtIn && <button onClick={() => setDeleting(r)}>Delete</button>}
        </li>
      ))}
    </ul>
  )

  return (
    <div className="library">
      <div className="row">
        <div>
          <h1>Arena editor</h1>
          <p className="quiet">Make your own practice spots on any map, or change a copy of ours. To share arenas, tick them and press Export. To add the arenas of somebody else, import their file or drop it on this page.</p>
        </div>
        <div className="actions">
          <input ref={picker} type="file" accept=".json,application/json" hidden onChange={e => { onFile(e.target.files?.[0]); e.target.value = '' }} />
          <button onClick={() => picker.current?.click()}>Import a file</button>
          <button disabled={items.length === 0} onClick={() => setExporting(true)}>Export{items.length > 0 ? ` ${items.length}` : ''}</button>
          <button className="main" onClick={() => setCreating({})}>New arena</button>
        </div>
      </div>
      {library.issues.some(i => i.isError) && (
        <div className="banner" role="alert">Some of your files have errors and are not used:
          <ul className="issues">{library.issues.filter(i => i.isError).map((i, n) => <li key={n}>{i.text}</li>)}</ul>
        </div>
      )}
      {drafts.length > 0 && (
        <section>
          <h2>Drafts</h2>
          <ul className="items">
            {drafts.map(d => (
              <li key={d.id}>
                <div><strong>{d.name}</strong><small>{modeName(d.mode)} on {mapName(d.map)}, not saved yet</small></div>
                <button onClick={() => edit(d.id)}>Continue</button>
                <button onClick={() => setDiscarding(d)}>Delete</button>
              </li>
            ))}
          </ul>
        </section>
      )}
      {groups.map(g => (
        <section key={g.mode}>
          <div className="row">
            <h2>{modeName(g.mode)}</h2>
            {modes.some(m => m.id === g.mode) && <button className="link" onClick={() => setCreating({ mode: g.mode })}>New {modeName(g.mode)} arena</button>}
          </div>
          {g.sets.length > 0 ? rowsOf(g.sets.map(rowOf)) : <p className="quiet">No arenas yet.</p>}
        </section>
      ))}
      <section>
        <div><h2>Presets</h2><small>Saved bot settings. You choose one on the Practice page, under Custom difficulty.</small></div>
        {rowsOf(presets)}
      </section>
      {creating && <NewArenas maps={maps} modes={modes} first={creating.mode} act={act} onOpen={file => { setCreating(undefined); onEdit(file) }} onClose={() => setCreating(undefined)} />}
      {discarding && (
        <Dialog title={`Delete the draft ${discarding.name}?`} onClose={() => setDiscarding(undefined)}>
          <p>It was never saved, so it is lost.</p>
          <div className="actions">
            <button onClick={() => setDiscarding(undefined)}>Keep it</button>
            <button className="stop" onClick={async () => { if (await act(() => api.discardDraft(discarding.id), 'Deleted.')) setDiscarding(undefined) }}>Delete</button>
          </div>
        </Dialog>
      )}
      {exporting && <ExportDialog items={items} act={act} onClose={() => setExporting(false)} />}
      {deleting && (
        <Dialog title={`Delete ${deleting.name}?`} onClose={() => setDeleting(undefined)}>
          <p>This removes the file from this PC. Export it first if you want to keep it.</p>
          <div className="actions">
            <button onClick={() => setDeleting(undefined)}>Keep it</button>
            <button className="stop" onClick={async () => { if (await act(() => api.delete({ kind: deleting.kind, id: deleting.id }), 'Deleted.')) setDeleting(undefined) }}>Delete</button>
          </div>
        </Dialog>
      )}
    </div>
  )
}

function ExportDialog({ items, act, onClose }: { items: Row[]; act: Act; onClose(): void }) {
  const [name, setName] = useState(items[0]?.name ?? '')
  const [author, setAuthor] = useState(() => localStorage.getItem('peeklab.author') ?? '')

  const run = async () => {
    const ok = await act(async () => {
      const { file, data } = await api.export(items.map(({ kind, id }) => ({ kind, id })), name, author)
      localStorage.setItem('peeklab.author', author)
      const link = document.createElement('a')
      link.href = URL.createObjectURL(data)
      link.download = file
      link.click()
      setTimeout(() => URL.revokeObjectURL(link.href), 10_000)
    }, 'Exported to your downloads folder.')
    if (ok) onClose()
  }

  return (
    <Dialog title="Export as one file" onClose={onClose}>
      <p className="quiet">{items.map(i => i.name).join(', ')}</p>
      <label className="field">Name<input value={name} maxLength={80} onChange={e => setName(e.target.value)} /></label>
      <label className="field">Author, if you want<input value={author} maxLength={80} onChange={e => setAuthor(e.target.value)} /></label>
      <div className="actions">
        <button onClick={onClose}>Cancel</button>
        <button className="main" onClick={run}>Export</button>
      </div>
    </Dialog>
  )
}
