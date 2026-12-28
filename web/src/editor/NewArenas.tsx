import { useState } from 'react'
import { api, type EditorFile, type Mode } from '../api'
import type { Act } from '../App'
import { Dialog } from '../Dialog'
import { mapName } from '../plan'

export function NewArenas({ maps, modes, first, act, onOpen, onClose }: { maps: string[]; modes: Mode[]; first?: string; act: Act; onOpen(file: EditorFile): void; onClose(): void }) {
  const [map, setMap] = useState(() => { const last = localStorage.getItem('peeklab.editor.map') ?? 'de_mirage'; return maps.includes(last) ? last : maps[0] ?? '' })
  const [mode, setMode] = useState(first ?? modes[0]?.id ?? '')
  const [name, setName] = useState('')
  const suggestion = `My ${mapName(map)} ${modes.find(m => m.id === mode)?.name ?? ''} arenas`

  const create = () => act(async () => {
    const file = await api.newArenas(map, mode, name.trim() || suggestion, localStorage.getItem('peeklab.author') ?? '')
    localStorage.setItem('peeklab.editor.map', map)
    onOpen(file)
  })

  if (maps.length === 0) return <Dialog title="New arena" onClose={onClose}><p>The maps come from the practice server, and it was not found. Right-click the PeekLab icon by the clock and choose Repair.</p></Dialog>
  return (
    <Dialog title="New arena" onClose={onClose}>
      <form onSubmit={e => { e.preventDefault(); void create() }}>
        <label className="field">Map<select value={map} onChange={e => setMap(e.target.value)}>{maps.map(m => <option key={m} value={m}>{mapName(m)}</option>)}</select></label>
        <label className="field">Mode<select value={mode} onChange={e => setMode(e.target.value)}>{modes.map(m => <option key={m.id} value={m.id}>{m.name}</option>)}</select></label>
        <p className="quiet">{modes.find(m => m.id === mode)?.description}</p>
        <label className="field">Name<input value={name} maxLength={80} placeholder={suggestion} onChange={e => setName(e.target.value)} /></label>
        <div className="actions"><button type="button" onClick={onClose}>Cancel</button><button className="main">Create</button></div>
      </form>
    </Dialog>
  )
}
