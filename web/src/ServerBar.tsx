import { useState } from 'react'
import { api, type Game, type Server } from './api'
import type { Act } from './App'
import { mapName } from './plan'

const words: Record<Server['status'], string> = { stopped: 'Stopped', starting: 'Starting…', ready: 'Ready', stopping: 'Stopping…', failed: 'Failed' }

export function ServerBar({ server, game, act }: { server: Server; game?: Game; act: Act }) {
  const [map, setMap] = useState('de_mirage')
  const [copied, setCopied] = useState(false)
  const off = server.status === 'stopped' || server.status === 'failed'
  const command = `connect ${server.address}`

  const copy = () => act(async () => {
    await navigator.clipboard.writeText(command)
    setCopied(true)
    setTimeout(() => setCopied(false), 1500)
  })

  return (
    <div className="server">
      <span className={`status ${server.status}`}><i />Server {words[server.status].toLowerCase()}</span>
      {off
        ? <>
            <label className="inline">Map
              <select value={server.maps.includes(map) ? map : ''} onChange={e => setMap(e.target.value)}>
                {!server.maps.includes(map) && <option value="">Choose</option>}
                {server.maps.map(m => <option key={m} value={m}>{mapName(m)}</option>)}
              </select>
            </label>
            <button className="main" onClick={() => act(() => api.startServer(map))}>Start server</button>
          </>
        : <>
            <span className="quiet">{mapName(server.map ?? '')}</span>
            {server.status === 'ready' && (game?.player === 'none' || !game) && (
              <>
                <a className="button main" href={`steam://connect/${server.address}`}>Join</a>
                <button className="command" onClick={copy} title="Copy, then paste it in the CS2 console">{copied ? 'Copied' : command}</button>
              </>
            )}
            <button onClick={() => act(() => api.stopServer())} disabled={server.status === 'stopping'}>Stop server</button>
          </>}
    </div>
  )
}
