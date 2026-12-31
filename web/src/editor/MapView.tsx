import { memo, useCallback, useEffect, useImperativeHandle, useLayoutEffect, useMemo, useRef, useState, type PointerEvent, type ReactNode, type Ref as ReactRef } from 'react'
import { api, type MapInfo } from '../api'
import { allRefs, change, isSometimes, itemAt, leaderOf, itemsOf, place, same, shift, sideways, swingTo, yawTo, type Arena, type Bot, type Kind, type Mark, type Ref, type Side, type Zone } from './model'
import type { Point, Surface } from './surface'

export type Tool = 'select' | Kind
export interface MapHandle {
  /** The place under the mouse with its floor, or the middle of the view. */
  target(): { x: number; y: number; floor?: number }
  /** Moves the view when the item is not in it. */
  reveal(ref: Ref): void
}
interface Props {
  ref: ReactRef<MapHandle>
  map: MapInfo
  surface: Surface
  arena: Arena
  /** The view starts at the arena again when this changes. */
  arenaKey: string
  refs: Ref[]
  marks: Mark[]
  tool: Tool
  onSelect(refs: Ref[]): void
  /** @param gesture The same for everything that belongs to one drag. */
  onChange(arena: Arena, refs: Ref[], gesture: string): void
  onPlaced(kind: Kind): void
  onRefuse(reason: string): void
}

interface View { x: number; y: number; zoom: number }
type Part = 'item' | 'turn' | 'edge' | Side
interface Drag {
  id: string
  part: Part | 'pan'
  /** The floor where it started. Its pane also counts when the mouse leaves it. */
  floor: number
  refs: Ref[]
  /** Everything is counted from the start, so that small steps do not add up to an error. */
  arena: Arena
  from: [number, number]
  screen: [number, number]
  view: View
  moved: boolean
  blocked: boolean
}

const zoomLimits = [0.02, 6] as const
const turnAt = 42, knobAt = 27
let gestures = 0

/** A map with several floors shows them next to each other. All have the same view, so a place is at the same spot in each. */
export function MapView({ ref, map, surface, arena, arenaKey, refs, marks, tool, onSelect, onChange, onPlaced, onRefuse }: Props) {
  const svg = useRef<SVGSVGElement>(null)
  const [all, setAll] = useState({ w: 0, h: 0 })
  const [view, setView] = useState<View>()
  const [ask, setAsk] = useState<{ places: Point[]; at: [number, number]; kind: Kind }>()
  const [free, setFree] = useState(true)
  const drag = useRef<Drag>(undefined)
  const mouse = useRef<[number, number]>(undefined)

  useLayoutEffect(() => {
    const watch = new ResizeObserver(([entry]) => setAll({ w: entry!.contentRect.width, h: entry!.contentRect.height }))
    watch.observe(svg.current!)
    return () => watch.disconnect()
  }, [])

  // One pane for each floor.
  const count = map.floors.length
  const size = useMemo(() => ({ w: all.w / count, h: all.h }), [all, count])
  const paneAt = (at: [number, number]) => Math.max(0, Math.min(count - 1, Math.floor(at[0] / (size.w || 1))))

  const fit = useCallback((points: readonly (readonly number[])[], margin: number): View => {
    const xs = points.map(p => p[0]!), ys = points.map(p => p[1]!)
    const [left, right, bottom, top] = [Math.min(...xs) - margin, Math.max(...xs) + margin, Math.min(...ys) - margin, Math.max(...ys) + margin]
    return { x: (left + right) / 2, y: (bottom + top) / 2, zoom: Math.min(size.w / (right - left), size.h / (top - bottom)) }
  }, [size])
  const whole = useCallback(() => {
    const b = surface.bounds
    return fit([[b.left, b.bottom], [b.right, b.top]], 150)
  }, [surface, fit])

  // Starts at the arena, or at the whole map when it is empty.
  const shown = useRef('')
  useEffect(() => {
    if (size.w === 0 || shown.current === arenaKey) return
    shown.current = arenaKey
    setAsk(undefined)
    const points = allRefs(arena).map(r => itemAt(arena, r)!.pos)
    setView(points.length > 0 ? fit(points, 500) : whole())
  }, [arenaKey, arena, size, fit, whole])
  useEffect(() => setAsk(undefined), [tool])

  const v = view ?? { x: 0, y: 0, zoom: 0.1 }
  /** Inside a pane. */
  const toScreen = (p: readonly number[]): [number, number] => [(p[0]! - v.x) * v.zoom + size.w / 2, (v.y - p[1]!) * v.zoom + size.h / 2]
  const toMap = (at: [number, number], floor = paneAt(at)): [number, number] => [(at[0] - floor * size.w - size.w / 2) / v.zoom + v.x, v.y - (at[1] - size.h / 2) / v.zoom]
  const pointer = (e: { clientX: number; clientY: number }): [number, number] => {
    const box = svg.current!.getBoundingClientRect()
    return [e.clientX - box.left, e.clientY - box.top]
  }
  const zoomBy = useCallback((factor: number, at?: [number, number]) => setView(old => {
    if (!old) return old
    const zoom = Math.max(zoomLimits[0], Math.min(zoomLimits[1], old.zoom * factor))
    // The place under the mouse stays where it is.
    const [dx, dy] = at ? [at[0] % size.w - size.w / 2, at[1] - size.h / 2] : [0, 0]
    return { zoom, x: old.x + dx / old.zoom - dx / zoom, y: old.y - dy / old.zoom + dy / zoom }
  }), [size])

  useEffect(() => {
    const element = svg.current!
    // React cannot stop the page from scrolling here.
    const wheel = (e: WheelEvent) => {
      e.preventDefault()
      const pixels = e.deltaMode === 1 ? e.deltaY * 30 : e.deltaY
      const box = element.getBoundingClientRect()
      zoomBy(Math.exp(-pixels * (e.ctrlKey ? 0.01 : 0.0016)), [e.clientX - box.left, e.clientY - box.top])
    }
    element.addEventListener('wheel', wheel, { passive: false })
    return () => element.removeEventListener('wheel', wheel)
  }, [zoomBy])

  useImperativeHandle(ref, () => ({
    target: () => {
      if (!mouse.current) return { x: v.x, y: v.y }
      const [x, y] = toMap(mouse.current)
      return { x, y, floor: paneAt(mouse.current) }
    },
    reveal: r => {
      const pos = itemAt(arena, r)?.pos
      if (!pos) return
      const [x, y] = toScreen(pos)
      if (x < 40 || y < 40 || x > size.w - 40 || y > size.h - 40) setView({ ...v, x: pos[0], y: pos[1] })
    },
  }))

  /** The places under the mouse, on the floor of that pane. */
  const placesAt = (at: [number, number]) => surface.at(...toMap(at)).filter(p => count === 1 || surface.floorOf(p[2]) === paneAt(at))

  const begin = (e: PointerEvent, part: Part | 'pan', items: Ref[], base = arena) => {
    svg.current!.setPointerCapture(e.pointerId)
    const screen = pointer(e)
    const floor = paneAt(screen)
    drag.current = { id: `drag-${++gestures}`, part, floor, refs: items, arena: base, from: toMap(screen, floor), screen, view: v, moved: false, blocked: false }
  }

  const onItem = (e: PointerEvent, item: Ref, part: Part = 'item') => {
    if (e.button !== 0) return
    e.stopPropagation()
    setAsk(undefined)
    if (part !== 'item') return begin(e, part, [item])
    const had = refs.some(r => same(r, item))
    if (e.shiftKey) return onSelect(had ? refs.filter(r => !same(r, item)) : [...refs, item])
    const next = had ? refs : [item]
    if (!had) onSelect(next)
    begin(e, 'item', next)
  }

  const putDown = (kind: Kind, pos: Point) => {
    const added = place(arena, kind, pos)
    onChange(added.arena, [added.ref], `place-${++gestures}`)
    onPlaced(kind)
    return added
  }

  const down = (e: PointerEvent) => {
    if (e.button > 2) return
    if (ask) { setAsk(undefined); if (e.button === 0) return }
    if (e.button !== 0 || tool === 'select') return begin(e, 'pan', [])
    const at = pointer(e)
    const places = placesAt(at)
    if (places.length === 0) {
      const other = surface.at(...toMap(at))
      return onRefuse(other.length > 0 ? 'This place is only on the other level. Click there instead.' : 'Nobody can stand here. Click on the walkable part of the map.')
    }
    if (places.length > 1) return setAsk({ places, at, kind: tool })
    const { arena: next, ref: added } = putDown(tool, places[0]!)
    // Dragging on right away turns it, or sizes a zone.
    begin(e, tool === 'zone' ? 'edge' : 'turn', [added], next)
    drag.current!.id = `place-${gestures}`
  }

  const move = (e: PointerEvent) => {
    const screen = pointer(e)
    mouse.current = screen
    const d = drag.current
    if (!d) { if (tool !== 'select') setFree(placesAt(screen).length > 0); return }
    // A shaky click is not a drag.
    if (!d.moved && Math.hypot(screen[0] - d.screen[0], screen[1] - d.screen[1]) < (d.id.startsWith('place') ? 12 : 4)) return
    d.moved = true
    if (d.part === 'pan') return setView({ ...d.view, x: d.view.x - (screen[0] - d.screen[0]) / d.view.zoom, y: d.view.y + (screen[1] - d.screen[1]) / d.view.zoom })
    const at = toMap(screen, d.floor)
    if (d.part === 'item') {
      const next = shift(d.arena, d.refs, at[0] - d.from[0], at[1] - d.from[1], surface)
      d.blocked = !next
      if (next) onChange(next, d.refs, d.id)
      return
    }
    const target = d.refs[0]!, item = itemAt(d.arena, target)!
    if (d.part === 'turn') {
      const yaw = yawTo(item.pos, at)
      onChange(change(d.arena, target, { yaw: e.shiftKey ? Math.round(yaw / 15) * 15 : yaw }), d.refs, d.id)
    } else if (d.part === 'edge') {
      const radius = Math.max(16, Math.min(2000, Math.round(Math.hypot(at[0] - item.pos[0], at[1] - item.pos[1]))))
      onChange(change(d.arena, target, { radius }), d.refs, d.id)
    } else {
      const bot = item as Bot, [x, y] = sideways(bot.yaw, d.part)
      const from = bot.swing?.directions.includes(d.part) ? bot.swing.maxDistance : 0
      onChange(change(d.arena, target, { swing: swingTo(bot, d.part, from + (at[0] - d.from[0]) * x + (at[1] - d.from[1]) * y) }), d.refs, d.id)
    }
  }

  const up = (e: PointerEvent) => {
    const d = drag.current
    drag.current = undefined
    if (!d) return
    if (svg.current!.hasPointerCapture(e.pointerId)) svg.current!.releasePointerCapture(e.pointerId)
    if (d.blocked) onRefuse('Nobody can stand there, so it stayed at the last good place.')
    if (d.part === 'pan' && !d.moved && e.button === 0) onSelect([])
    // A click on one of several selected items selects only that one.
    if (d.part === 'item' && !d.moved && d.refs.length > 1) {
      const [atX, atY] = pointer(e)
      const hit = d.refs.find(r => {
        const pos = itemAt(arena, r)!.pos, [x, y] = toScreen(pos)
        return surface.floorOf(pos[2]) === d.floor && Math.hypot(x + d.floor * size.w - atX, y - atY) < 14
      })
      if (hit) onSelect([hit])
    }
  }

  const single = refs.length === 1 ? refs[0] : undefined
  const draw = (r: Ref): ReactNode => {
    const item = itemAt(arena, r)!
    const [x, y] = toScreen(item.pos)
    const on = refs.some(o => same(o, r)), alone = single && same(single, r)
    const mark = marks.find(m => m.ref && same(m.ref, r))
    const name = r.kind === 'bot' ? `${(item as Bot).id}${isSometimes(arena.botSpots ?? [], item as Bot) ? ', plays sometimes' : ''}` : r.kind === 'spawn' ? `Player start ${r.index + 1}` : `Route zone ${r.index + 1}`
    const className = `item ${r.kind}${r.kind === 'bot' && leaderOf(item as Bot) ? ' partner' : ''}${r.kind === 'bot' && isSometimes(arena.botSpots ?? [], item as Bot) ? ' sometimes' : ''}${on ? ' on' : ''}${mark ? ' marked' : ''}`
    const body = (
      <g className="grab" onPointerDown={e => onItem(e, r)}>
        <title>{mark ? `${name}: ${mark.text}` : name}</title>
        {r.kind !== 'zone' && <path className="look" d="M9 -9 L22 0 L9 9 Z" transform={`rotate(${-(item as Bot).yaw})`} />}
        <circle className="hit" r="16" />
        <circle className="dot" r={r.kind === 'zone' ? 11 : 10} />
        {r.kind === 'zone' && <text dy="4.5">{r.index + 1}</text>}
        {r.kind === 'spawn' && (arena.playerSpawns ?? []).length > 1 && <text dy="4.5">{r.index + 1}</text>}
        {r.kind === 'bot' && (item as Bot).stance === 'crouch' && <path className="low" d="M-4 -2 L0 2.5 L4 -2" />}
        {mark && <g className="alert" transform="translate(11 -11)"><circle r="7" /><text dy="4">!</text></g>}
      </g>
    )
    if (r.kind === 'zone') {
      const radius = (item as Zone).radius * v.zoom
      return (
        <g key={`zone${r.index}`} className={className} transform={`translate(${x} ${y})`}>
          <circle className="area" r={radius} />
          <circle className="edge" r={radius} onPointerDown={e => { if (e.button === 0) { if (!on) onSelect([r]); onItem(e, r, 'edge') } }}><title>Drag to resize</title></circle>
          {body}
        </g>
      )
    }
    const bot = r.kind === 'bot' ? item as Bot : undefined
    return (
      <g key={`${r.kind}${r.index}`} className={className} transform={`translate(${x} ${y})`}>
        {bot && (['left', 'right'] as const).map(side => {
          const [dx, dy] = sideways(bot.yaw, side)
          const length = bot.swing?.directions.includes(side) ? bot.swing.maxDistance * v.zoom : 0
          if (!length && !alone) return null
          const knob = Math.max(knobAt, length + 12)
          return (
            <g key={side}>
              {length > 0 && <path className="swing" d={`M0 0 L${dx * length} ${-dy * length}`} />}
              {length > 0 && <circle className="end" cx={dx * length} cy={-dy * length} r="4" />}
              {alone && (
                <g className="handle" transform={`translate(${dx * knob} ${-dy * knob}) rotate(${-Math.atan2(dy, dx) * 180 / Math.PI})`} onPointerDown={e => onItem(e, r, side)}>
                  <title>{`Drag out for a swing to the bot's ${side}`}</title>
                  <circle className="hit" r="12" /><path d="M-4 -6 L5 0 L-4 6 Z" />
                </g>
              )}
            </g>
          )
        })}
        {alone && (
          <g className="handle turn" transform={`rotate(${-(item as Bot).yaw})`} onPointerDown={e => onItem(e, r, 'turn')}>
            <title>Drag to turn</title>
            <path d={`M22 0 L${turnAt - 6} 0`} /><circle className="hit" cx={turnAt} r="12" /><circle cx={turnAt} r="6" />
          </g>
        )}
        {body}
      </g>
    )
  }

  // What is selected is on top, so that its handles can be reached.
  const order = useMemo(() => [...allRefs(arena)].sort((a, b) => Number(refs.some(r => same(r, a))) - Number(refs.some(r => same(r, b)))), [arena, refs])
  const floorOf = (p: Point) => surface.floorOf(p[2])
  /** A line between two places. Between two floors it is on both. */
  const line = (from: Point, to: Point, floor: number) => floorOf(from) === floor || floorOf(to) === floor ? `M${toScreen(from).join(' ')} L${toScreen(to).join(' ')}` : ''
  const route = [...(arena.playerSpawns ?? []).slice(0, 1), ...itemsOf(arena, 'zone')].map(i => i.pos)

  return (
    <div className="map">
      <svg ref={svg} className={tool === 'select' ? '' : free ? 'placing' : 'placing no'} role="application" aria-label="Map" onPointerDown={down} onPointerMove={move}
        onPointerUp={up} onPointerCancel={up} onPointerLeave={() => { if (!drag.current) mouse.current = undefined }} onContextMenu={e => e.preventDefault()}>
        {map.floors.map((f, floor) => (
          <svg key={floor} x={floor * size.w} width={size.w} height={size.h}>
            <g transform={`translate(${size.w / 2} ${size.h / 2}) scale(${v.zoom}) translate(${-v.x} ${v.y})`}><Ground map={map} floor={floor} /></g>
            {(arena.botSpots ?? []).map(b => {
              const leader = arena.botSpots!.find(l => l.id === leaderOf(b))
              return leader && <path key={b.id} className="trade" d={line(leader.pos, b.pos, floor)} />
            })}
            {route.length > 1 && <path className="route" d={route.slice(1).map((to, i) => line(route[i]!, to, floor)).join('')} />}
            {order.filter(r => floorOf(itemAt(arena, r)!.pos) === floor).map(draw)}
            {count > 1 && <text className="level" x="16" y="28">{f.name === '' ? 'Main level' : `${f.name[0]!.toUpperCase()}${f.name.slice(1)} level`}</text>}
          </svg>
        ))}
        {map.floors.slice(1).map((_, i) => <path key={i} className="between" d={`M${(i + 1) * size.w} 0 V${size.h}`} />)}
      </svg>
      {ask && (
        <div className="ask" role="dialog" aria-label="Which level?" style={{ left: Math.min(ask.at[0] + 14, all.w - 190), top: Math.min(ask.at[1] + 14, size.h - 60 - ask.places.length * 44) }}>
          <strong>Which level?</strong>
          {ask.places.map((p, i) => <button key={p[2]} autoFocus={i === 0} onClick={() => { putDown(ask.kind, p); setAsk(undefined) }}>{levelName(i, ask.places.length)}<small>height {Math.round(p[2])}</small></button>)}
        </div>
      )}
      <div className="zoom">
        <button onClick={() => zoomBy(1.5)} aria-label="Zoom in">+</button>
        <button onClick={() => zoomBy(1 / 1.5)} aria-label="Zoom out">−</button>
        <button onClick={() => setView(whole())}>Whole map</button>
      </div>
    </div>
  )
}

/** From high to low. */
export const levelName = (i: number, all: number) => i === 0 ? 'Upper' : i === all - 1 ? 'Lower' : all === 3 ? 'Middle' : `Level ${all - i}`

/**
 * The picture, on top of the walkable surface. That shows the parts that a picture leaves out, and maps without a picture.
 * @param pictureOnly Leaves out the surface when there is a picture. Much faster, for many small maps on a page.
 */
export const Ground = memo(function Ground({ map, floor, pictureOnly = false }: { map: MapInfo; floor: number; pictureOnly?: boolean }) {
  const bands = useMemo(() => {
    if (pictureOnly && map.floors[floor]!.hasPicture) return []
    const { min, max } = map.floors[floor]!
    const shapes = map.shapes.map(s => ({ s, z: s.reduce((sum, c) => sum + map.corners[c * 3 + 2]!, 0) / s.length })).filter(({ z }) => z >= min && z < max)
    const low = Math.min(...shapes.map(s => s.z)), high = Math.max(...shapes.map(s => s.z))
    // Higher places are lighter.
    const paths = Array.from({ length: 8 }, () => [] as string[])
    for (const { s, z } of shapes)
      paths[Math.min(7, Math.floor((z - low) / (high - low || 1) * 8))]!.push(`M${s.map(c => `${Math.round(map.corners[c * 3]!)} ${Math.round(-map.corners[c * 3 + 1]!)}`).join('L')}Z`)
    return paths.map(p => p.join(''))
  }, [map, floor, pictureOnly])
  return (
    <>
      <g className="ground">{bands.map((d, i) => <path key={i} d={d} style={{ '--height': `${i * 5}%` } as React.CSSProperties} />)}</g>
      {map.floors[floor]!.hasPicture && <image href={api.picture(map.id, floor)} x={map.x} y={-map.y} width={map.size} height={map.size} />}
    </>
  )
})
