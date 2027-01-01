import type { MapInfo } from '../api'

// Heights from the walkable surface of the game. No React in here, so it is easy to test.

export type Point = [number, number, number]

/** Two heights closer than this are the same floor: nobody fits in between. */
const sameFloor = 48
/** The surface ends a bit before the wall, so a click just next to it still counts. */
const reach = 16
const cell = 256

const round = (n: number) => Math.round(n * 10) / 10
type Triangle = [Point, Point, Point]

export class Surface {
  private readonly cells = new Map<string, Triangle[]>()
  readonly bounds = { left: Infinity, right: -Infinity, bottom: Infinity, top: -Infinity }

  constructor(readonly map: MapInfo) {
    const corner = (i: number): Point => [map.corners[i * 3]!, map.corners[i * 3 + 1]!, map.corners[i * 3 + 2]!]
    for (const shape of map.shapes) {
      const points = shape.map(corner)
      for (let i = 2; i < points.length; i++) this.add([points[0]!, points[i - 1]!, points[i]!])
    }
  }

  private add(t: Triangle) {
    const [xs, ys] = [t.map(p => p[0]), t.map(p => p[1])]
    const [left, right, bottom, top] = [Math.min(...xs), Math.max(...xs), Math.min(...ys), Math.max(...ys)]
    const b = this.bounds
    b.left = Math.min(b.left, left); b.right = Math.max(b.right, right)
    b.bottom = Math.min(b.bottom, bottom); b.top = Math.max(b.top, top)
    // Also in the cells that are only in reach.
    for (let x = Math.floor((left - reach) / cell); x <= Math.floor((right + reach) / cell); x++)
      for (let y = Math.floor((bottom - reach) / cell); y <= Math.floor((top + reach) / cell); y++) {
        const key = `${x},${y}`
        const list = this.cells.get(key)
        if (list) list.push(t); else this.cells.set(key, [t])
      }
  }

  /** The places where somebody can stand at a point, from high to low. Empty when there are none. */
  at(x: number, y: number): Point[] {
    const near = this.cells.get(`${Math.floor(x / cell)},${Math.floor(y / cell)}`) ?? []
    let found = near.flatMap(t => { const z = heightIn(t, x, y); return z === null ? [] : [[x, y, z] as Point] })
    if (found.length === 0) {
      const edges = near.map(t => nearest(t, x, y)).sort((a, b) => a.away - b.away)
      const best = edges[0]
      // Only what is about as close as the closest, so that a far floor is not offered.
      if (best && best.away <= reach) found = edges.filter(e => e.away <= best.away + 1).map(e => e.point)
    }
    const places: Point[] = []
    for (const p of found.sort((a, b) => b[2] - a[2]))
      if (places.length === 0 || places.at(-1)![2] - p[2] > sameFloor) places.push([round(p[0]), round(p[1]), round(p[2])])
    return places
  }

  /** The place at a point that is closest to a height, for example while something is moved along a ramp. */
  closest(x: number, y: number, height: number, floor?: number): Point | undefined {
    return this.at(x, y).filter(p => floor === undefined || this.floorOf(p[2]) === floor).sort((a, b) => Math.abs(a[2] - height) - Math.abs(b[2] - height))[0]
  }

  floorOf(height: number): number {
    const i = this.map.floors.findIndex(f => height >= f.min && height < f.max)
    return Math.max(0, i)
  }
}

function heightIn([a, b, c]: Triangle, x: number, y: number): number | null {
  const area = (b[1] - c[1]) * (a[0] - c[0]) + (c[0] - b[0]) * (a[1] - c[1])
  if (area === 0) return null
  const u = ((b[1] - c[1]) * (x - c[0]) + (c[0] - b[0]) * (y - c[1])) / area
  const v = ((c[1] - a[1]) * (x - c[0]) + (a[0] - c[0]) * (y - c[1])) / area
  const w = 1 - u - v, least = -1e-6
  return u >= least && v >= least && w >= least ? u * a[2] + v * b[2] + w * c[2] : null
}

function nearest(t: Triangle, x: number, y: number): { away: number; point: Point } {
  let best = { away: Infinity, point: t[0] }
  for (let i = 0; i < 3; i++) {
    const a = t[i]!, b = t[(i + 1) % 3]!
    const [dx, dy] = [b[0] - a[0], b[1] - a[1]]
    const f = Math.max(0, Math.min(1, ((x - a[0]) * dx + (y - a[1]) * dy) / (dx * dx + dy * dy || 1)))
    const point: Point = [a[0] + f * dx, a[1] + f * dy, a[2] + f * (b[2] - a[2])]
    const away = Math.hypot(point[0] - x, point[1] - y)
    if (away < best.away) best = { away, point }
  }
  return best
}
