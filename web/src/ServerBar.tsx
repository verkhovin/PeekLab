import { useState } from 'react'
import { api, type ArenaSet, type Game, type Server } from './api'
import type { Act } from './App'
import { mapName } from './plan'

const words: Record<Server['status'], string> = { stopped: 'Stopped', starting: 'Starting…', ready: 'Ready', stopping: 'Stopping…', failed: 'Failed' }

export function ServerBar({ server, game, sets, act }: { server: Server; game?: Game; sets: ArenaSet[]; act: Act }) {
  const [map, setMap] = useState(() => localStorage.getItem('peeklab.map') ?? 'de_mirage')
  const [copied, setCopied] = useState(false)
  const off = server.status === 'stopped' || server.status === 'failed'
  const command = `connect ${server.address}`

  const copy = () => act(async () => {
    await navigator.clipboard.writeText(command)
    setCopied(true)
    setTimeout(() => setCopied(false), 1500)
  })

  const choose = (next: string) => {
    setMap(next)
    localStorage.setItem('peeklab.map', next)
    // A running session ends with the old map, so its player should want that.
    if (server.status === 'ready' && next !== server.map) void act(() => api.changeMap(next))
  }
  const ready = server.status === 'ready' && !server.nextMap
  // Arenas of any mode count, because the mode can be chosen later.
  const withArenas = server.maps.filter(m => sets.some(s => s.map === m)), without = server.maps.filter(m => !withArenas.includes(m))
  const shown = off ? (server.maps.includes(map) ? map : '') : server.nextMap ?? server.map ?? ''
  const option = (m: string) => <option key={m} value={m}>{mapName(m)}</option>

  return (
    <div className="server">
      <span className={`status ${server.nextMap ? 'starting' : server.status}`}><i />{server.nextMap ? 'Loading the map…' : `Server ${words[server.status].toLowerCase()}`}</span>
      <label className="inline">Map
        <select value={shown} disabled={!off && !ready} title={game?.session ? 'Changing the map ends this practice' : undefined} onChange={e => choose(e.target.value)}>
          {!server.maps.includes(shown) && <option value={shown}>{shown === '' ? 'Choose' : mapName(shown)}</option>}
          {withArenas.length > 0 && <optgroup label="With arenas">{withArenas.map(option)}</optgroup>}
          <optgroup label="No arenas yet">{without.map(option)}</optgroup>
        </select>
      </label>
      {off
        ? <button className="main" onClick={() => act(() => api.startServer(shown))}>Start server</button>
        : <>
            {ready && (game?.player === 'none' || !game) && (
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
