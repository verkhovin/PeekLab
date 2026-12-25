import { useState } from 'react'
import { api, type ImportAction, type ImportCheck, type ImportItem } from './api'
import type { Act } from './App'
import { Dialog } from './Dialog'
import { mapName } from './plan'

export interface ImportFile { file: string; text: string; check: ImportCheck }

const start = (item: ImportItem): ImportAction => item.taken ? 'keepBoth' : 'add'
const idOf = (item: ImportItem) => `${item.kind}/${item.id}`

export function ImportDialog({ file, text, check, act, onClose }: ImportFile & { act: Act; onClose(): void }) {
  const [actions, setActions] = useState<Record<string, ImportAction>>(() => Object.fromEntries(check.items.map(i => [idOf(i), start(i)])))
  const [busy, setBusy] = useState(false)
  const count = Object.values(actions).filter(a => a !== 'skip').length
  const errors = check.issues.filter(i => i.isError)
  const warnings = check.issues.filter(i => !i.isError)

  if (check.items.length === 0) {
    return (
      <Dialog title="This file cannot be imported" onClose={onClose}>
        <Issues issues={errors} />
        <div className="actions"><button onClick={onClose}>Close</button></div>
      </Dialog>
    )
  }

  const run = async () => {
    setBusy(true)
    const choices = check.items.map(i => ({ kind: i.kind, id: i.id, action: actions[idOf(i)]! }))
    if (await act(() => api.import(file, text, choices), `Imported ${count} ${count === 1 ? 'item' : 'items'}.`)) onClose()
    else setBusy(false)
  }

  return (
    <Dialog title={check.name || file} onClose={onClose}>
      <p className="quiet">{check.author ? `By ${check.author}. ` : ''}Nothing is added until you press Import.</p>
      <ul className="items">
        {check.items.map(item => (
          <li key={idOf(item)}>
            <div>
              <strong>{item.name}</strong>
              <small>{item.kind === 'arenaSet' ? `${item.arenas} ${item.mode} ${item.arenas === 1 ? 'arena' : 'arenas'} on ${mapName(item.map ?? '')}` : `Preset${item.mode ? ` for ${item.mode}` : ''}`}</small>
              {item.taken && <small className="warn">{item.taken === 'builtIn' ? 'Has the same ID as built-in content.' : 'You already have this one.'}</small>}
            </div>
            <select aria-label={`What to do with ${item.name}`} value={actions[idOf(item)]} onChange={e => setActions(a => ({ ...a, [idOf(item)]: e.target.value as ImportAction }))}>
              {!item.taken && <option value="add">Add</option>}
              {item.taken && <option value="keepBoth">Keep both</option>}
              {item.taken === 'user' && <option value="replace">Replace mine</option>}
              <option value="skip">Skip</option>
            </select>
          </li>
        ))}
      </ul>
      {check.missingModes.length > 0 && <p className="warn">Your server does not have this mode: {check.missingModes.join(', ')}. You can import it, but not play it yet.</p>}
      {warnings.length > 0 && <details><summary>{warnings.length} {warnings.length === 1 ? 'remark' : 'remarks'}</summary><Issues issues={warnings} /></details>}
      <div className="actions">
        <button onClick={onClose}>Cancel</button>
        <button className="main" disabled={count === 0 || busy} onClick={run}>Import{count > 0 ? ` ${count}` : ''}</button>
      </div>
    </Dialog>
  )
}

function Issues({ issues }: { issues: ImportCheck['issues'] }) {
  return (
    <ul className="issues">
      {issues.slice(0, 20).map((i, n) => <li key={n}>{i.arena ? `Arena ${i.arena}, ` : ''}{i.field === 'file' ? 'The file' : i.field} {i.message}</li>)}
      {issues.length > 20 && <li>And {issues.length - 20} more.</li>}
    </ul>
  )
}
