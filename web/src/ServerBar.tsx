import { useState } from 'react'
import { api, type ArenaSet, type Game, type Server } from './api'
import type { Act } from './App'
import { isOff, mapName } from './plan'

const words: Record<Server['status'], string> = { stopped: 'Stopped', starting: 'Starting…', ready: 'Ready', stopping: 'Stopping…', failed: 'Failed' }

export function ServerBar({ server, game, sets, map, onMap, act }: { server: Server; game?: Game; sets: ArenaSet[]; map: string; onMap(map: string): void; act: Act }) {
  const [copied, setCopied] = useState(false)
  const off = isOff(server)
  const command = `connect ${server.address}`

  const copy = () => act(async () => {
    await navigator.clipboard.writeText(command)
    setCopied(true)
    setTimeout(() => setCopied(false), 1500)
  })

  const choose = (next: string) => {
    onMap(next)
    // A running session ends with the old map, so its player should want that.
    if (server.status === 'ready' && next !== server.map) void act(() => api.changeMap(next))
  }
  const ready = server.status === 'ready' && !server.nextMap
  // Arenas of any mode count, because the mode can be chosen later.
  const withArenas = server.maps.filter(m => sets.some(s => s.map === m)), without = server.maps.filter(m => !withArenas.includes(m))
  const option = (m: string) => <option key={m} value={m}>{mapName(m)}</option>

  return (
    <div className="server">
      <span className={`status ${server.nextMap ? 'starting' : server.status}`}><i />{server.nextMap ? 'Loading the map…' : `Server ${words[server.status].toLowerCase()}`}</span>
      <label className="inline">Map
        <select value={map} disabled={!off && !ready} title={game?.session ? 'Changing the map ends this practice' : undefined} onChange={e => choose(e.target.value)}>
          {!server.maps.includes(map) && <option value={map}>{map === '' ? 'Choose' : mapName(map)}</option>}
          {withArenas.length > 0 && <optgroup label="With arenas">{withArenas.map(option)}</optgroup>}
          <optgroup label="No arenas yet">{without.map(option)}</optgroup>
        </select>
      </label>
      {off
        ? <button disabled={map === ''} onClick={() => act(() => api.startServer(map))}>Start server</button>
        : <>
            {ready && (game?.player === 'none' || !game) && (
              <>
                <a className="button main" href={`steam://connect/${server.address}`}>Join</a>
                <button className="command" onClick={copy} title="If Join does nothing: copy this, then paste it in the CS2 console">{copied ? 'Copied' : command}</button>
              </>
            )}
            <button onClick={() => act(() => api.stopServer())} disabled={server.status === 'stopping'}>Stop server</button>
          </>}
    </div>
  )
}
