import { useEffect, useState } from 'react'
import { api, type ArenaSet, type MapInfo } from './api'
import { Ground } from './editor/MapView'
import { allRefs, itemAt, leaderOf, sideways } from './editor/model'

const width = 264, height = 132
/** Map units around the outermost items, and the least that a preview shows. */
const margin = 250, least = 1100

/** The map for the previews. Without it, for example when CS2 files cannot be read, they only show the arena. */
export function useMap(id: string): MapInfo | undefined {
  const [map, setMap] = useState<MapInfo>()
  useEffect(() => {
    if (id === '') return
    let current = true
    api.map(id).then(m => { if (current) setMap(m) }, () => {})
    return () => { current = false }
  }, [id])
  return map?.id === id ? map : undefined
}

/** A small, still picture of an arena, with the same signs as the editor. */
export function ArenaPreview({ arena, map }: { arena: ArenaSet['arenas'][number]; map?: MapInfo }) {
  const points = allRefs(arena).map(r => itemAt(arena, r)!.pos)
  if (points.length === 0) return null
  const xs = points.map(p => p[0]), ys = points.map(p => p[1])
  const [left, right, bottom, top] = [Math.min(...xs) - margin, Math.max(...xs) + margin, Math.min(...ys) - margin, Math.max(...ys) + margin]
  const [x, y] = [(left + right) / 2, (bottom + top) / 2]
  const zoom = Math.min(width / Math.max(right - left, least), height / Math.max(top - bottom, least / 2))
  const at = (p: readonly number[]) => `${(p[0]! - x) * zoom + width / 2} ${(y - p[1]!) * zoom + height / 2}`
  const start = arena.playerSpawns[0] ?? arena.botSpots[0]!
  const floor = map ? Math.max(0, map.floors.findIndex(f => start.pos[2] >= f.min && start.pos[2] < f.max)) : 0
  const path = [...arena.playerSpawns.slice(0, 1), ...arena.route].map(i => at(i.pos))

  return (
    <svg className="preview" viewBox={`0 0 ${width} ${height}`} aria-hidden="true">
      {map && (
        <g className="picture" transform={`translate(${width / 2} ${height / 2}) scale(${zoom}) translate(${-x} ${y})`}>
          <Ground map={map} floor={floor} pictureOnly />
        </g>
      )}
      {arena.route.length > 0 && <path className="route" d={`M${path.join(' L')}`} />}
      {arena.botSpots.map(b => (
        <g key={b.id} className={`item bot${leaderOf(b) ? ' partner' : ''}`} transform={`translate(${at(b.pos)})`}>
          {b.swing?.directions.map(side => {
            const [dx, dy] = sideways(b.yaw, side), length = b.swing!.maxDistance * zoom
            return <path key={side} className="swing" d={`M0 0 L${dx * length} ${-dy * length}`} />
          })}
          <path className="look" d="M5 -5 L12 0 L5 5 Z" transform={`rotate(${-b.yaw})`} />
          <circle className="dot" r="5" />
        </g>
      ))}
      {arena.playerSpawns.map((s, i) => (
        <g key={i} className="item spawn" transform={`translate(${at(s.pos)})`}>
          <path className="look" d="M6 -6 L14 0 L6 6 Z" transform={`rotate(${-s.yaw})`} />
          <circle className="dot" r="6" />
        </g>
      ))}
    </svg>
  )
}
