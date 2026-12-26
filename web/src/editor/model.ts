import type { EditorIssue, Setting } from '../api'
import type { Point, Surface } from './surface'

// Changes to an arena set. Nothing is changed in place, and fields that this page does not know are kept.
// No React in here, so it is easy to test.

export type Side = 'left' | 'right'
export type Style = 'wide' | 'jiggle'
export interface Swing { directions: Side[]; styles: Style[]; minDelayMs: number; maxDelayMs: number; maxDistance: number }
export interface Spawn { pos: Point; yaw: number; pitch?: number }
export interface Bot { id: string; pos: Point; yaw: number; stance?: 'stand' | 'crouch'; swing?: Swing | null; weight?: number; jitterRadius?: number }
export interface Zone { pos: Point; radius: number; activates?: string[] }
export interface Arena {
  id: string; name: string; playerSpawns?: Spawn[]; botSpots?: Bot[]; route?: Zone[]; overrides?: Record<string, unknown>
}
export interface SetFile { id: string; name: string; author?: string; map: string; mode: string; arenas: Arena[] }

export type Kind = 'spawn' | 'bot' | 'zone'
export interface Ref { kind: Kind; index: number }
export type Item = Spawn | Bot | Zone

const lists = { spawn: 'playerSpawns', bot: 'botSpots', zone: 'route' } as const
export const kinds: Kind[] = ['zone', 'spawn', 'bot']
export const kindName: Record<Kind, string> = { spawn: 'Player start', bot: 'Bot', zone: 'Route zone' }

export const itemsOf = (arena: Arena, kind: Kind): readonly Item[] => arena[lists[kind]] ?? []
export const itemAt = (arena: Arena, ref: Ref): Item | undefined => itemsOf(arena, ref.kind)[ref.index]
export const same = (a: Ref, b: Ref) => a.kind === b.kind && a.index === b.index
export const allRefs = (arena: Arena): Ref[] => kinds.flatMap(kind => itemsOf(arena, kind).map((_, index) => ({ kind, index })))

export const degrees = (yaw: number) => { const d = Math.round(((yaw + 180) % 360 + 360) % 360 - 180); return d === -180 ? 180 : d }
export const yawTo = (from: readonly number[], to: readonly number[]) => degrees(Math.atan2(to[1]! - from[1]!, to[0]! - from[0]!) * 180 / Math.PI)

/** The direction in which a swing goes, as a step of length 1. */
export function sideways(yaw: number, side: Side): [number, number] {
  const angle = (yaw + (side === 'left' ? 90 : -90)) * Math.PI / 180
  return [Math.cos(angle), Math.sin(angle)]
}

export function freeName(start: string, taken: Iterable<string>): string {
  const used = new Set(taken)
  const base = start.replace(/-\d+$/, '')
  if (!used.has(start)) return start
  for (let n = 2; ; n++) if (!used.has(`${base}-${n}`)) return `${base}-${n}`
}

/** What the game accepts as an ID: a-z, 0-9, - and _. */
export const toId = (text: string) => text.trim().toLowerCase().replace(/[^a-z0-9_]+/g, '-').replace(/^[-_]+|-+$/g, '').slice(0, 58).replace(/-+$/, '')

export function change(arena: Arena, ref: Ref, fields: Partial<Spawn & Bot & Zone>): Arena {
  return { ...arena, [lists[ref.kind]]: itemsOf(arena, ref.kind).map((item, i) => i === ref.index ? { ...item, ...fields } : item) }
}

export function add(arena: Arena, kind: Kind, item: Item): { arena: Arena; ref: Ref } {
  const list = itemsOf(arena, kind)
  return { arena: { ...arena, [lists[kind]]: [...list, item] }, ref: { kind, index: list.length } }
}

export function place(arena: Arena, kind: Kind, pos: Point): { arena: Arena; ref: Ref } {
  if (kind === 'zone') return add(arena, kind, { pos, radius: 80, activates: [] })
  const start = arena.playerSpawns?.[0]
  if (kind === 'spawn') return add(arena, kind, { pos, yaw: start?.yaw ?? 0, pitch: 0 })
  // Looking at the player is the best guess.
  return add(arena, kind, {
    id: freeName('bot-1', (arena.botSpots ?? []).map(b => b.id)), pos, yaw: start ? yawTo(pos, start.pos) : 0,
    stance: 'stand', swing: null, weight: 1, jitterRadius: 0,
  })
}

export function remove(arena: Arena, refs: Ref[]): Arena {
  const keep = <T>(kind: Kind, list: T[] | undefined) => (list ?? []).filter((_, index) => !refs.some(r => same(r, { kind, index })))
  const botSpots = keep('bot', arena.botSpots)
  const gone = (arena.botSpots ?? []).filter(b => !botSpots.includes(b)).map(b => b.id)
  return {
    ...arena, playerSpawns: keep('spawn', arena.playerSpawns), botSpots,
    route: keep('zone', arena.route).map(z => z.activates?.some(a => gone.includes(a)) ? { ...z, activates: z.activates.filter(a => !gone.includes(a)) } : z),
  }
}

export function renameBot(arena: Arena, index: number, id: string): Arena {
  const old = arena.botSpots?.[index]?.id
  return {
    ...change(arena, { kind: 'bot', index }, { id }),
    route: (arena.route ?? []).map(z => ({ ...z, activates: z.activates?.map(a => a === old ? id : a) ?? [] })),
  }
}

export function moveZone(arena: Arena, index: number, by: -1 | 1): Arena {
  const route = [...arena.route ?? []]
  const [zone] = route.splice(index, 1)
  if (zone) route.splice(index + by, 0, zone)
  return { ...arena, route }
}

/** Moves everything by the same distance. Returns nothing when nobody could stand at one of the new places. */
export function shift(arena: Arena, refs: Ref[], dx: number, dy: number, surface: Surface): Arena | undefined {
  let next = arena
  for (const ref of refs) {
    const pos = itemAt(arena, ref)?.pos
    const place = pos && surface.closest(pos[0] + dx, pos[1] + dy, itemAt(arena, ref)!.pos[2])
    if (!place) return undefined
    next = change(next, ref, { pos: place })
  }
  return next
}

/** Drags the end of a swing. A very short swing disappears, because the bot would stay behind its cover. */
export function swingTo(bot: Bot, side: Side, distance: number): Swing | null {
  const now = bot.swing
  const others = (now?.directions ?? []).filter(d => d !== side)
  if (distance < 12) return others.length > 0 ? { ...now!, directions: others } : null
  return {
    ...now ?? { styles: ['wide'], minDelayMs: 300, maxDelayMs: 1500 },
    directions: (['left', 'right'] as const).filter(d => d === side || others.includes(d)),
    maxDistance: Math.min(1000, Math.round(distance)),
  } as Swing
}

export type Clip = { kind: Kind; item: Item }[]

/** In the order of the arena, whatever was selected first. */
export const copyOf = (arena: Arena, refs: Ref[]): Clip =>
  allRefs(arena).filter(r => refs.some(x => same(x, r))).map(r => ({ kind: r.kind, item: structuredClone(itemAt(arena, r)!) }))

/** Puts copies around a point. Returns nothing when nobody could stand at one of the places. */
export function paste(arena: Arena, clip: Clip, x: number, y: number, surface: Surface): { arena: Arena; refs: Ref[] } | undefined {
  const [xs, ys] = [clip.map(c => c.item.pos[0]), clip.map(c => c.item.pos[1])]
  const [dx, dy] = [x - (Math.min(...xs) + Math.max(...xs)) / 2, y - (Math.min(...ys) + Math.max(...ys)) / 2]
  const names = new Map<string, string>()
  const used = new Set((arena.botSpots ?? []).map(b => b.id))
  for (const { kind, item } of clip) {
    if (kind !== 'bot') continue
    const id = freeName((item as Bot).id, used)
    used.add(id)
    names.set((item as Bot).id, id)
  }
  const refs: Ref[] = []
  let next = arena
  for (const { kind, item } of clip) {
    const pos = surface.closest(item.pos[0] + dx, item.pos[1] + dy, item.pos[2])
    if (!pos) return undefined
    const copy = { ...structuredClone(item), pos }
    if (kind === 'bot') (copy as Bot).id = names.get((item as Bot).id)!
    // A zone wakes the copies, or the same bots when they were not copied.
    if (kind === 'zone') (copy as Zone).activates = ((item as Zone).activates ?? []).map(a => names.get(a) ?? a).filter(a => used.has(a))
    const added = add(next, kind, copy)
    next = added.arena
    refs.push(added.ref)
  }
  return { arena: next, refs }
}

/** A JSON value for a setting. The page itself keeps all settings as text. */
export const toJson = (setting: Setting, value: string): unknown =>
  setting.kind === 'switch' ? value === 'true' : setting.kind === 'weapon' ? value : Number(value)

// ---- history ----

/** One state of the editor. The selection comes back with undo, so that the user sees what changed. */
export interface State { set: SetFile; arena: number; refs: Ref[] }
export interface History { now: State; past: State[]; future: State[]; gesture?: string }
const steps = 500

export const start = (set: SetFile): History => ({ now: { set, arena: 0, refs: [] }, past: [], future: [] })

/** @param gesture Changes with the same name in a row are one step, for example everything that happens in one drag. */
export function edit(history: History, now: State, gesture?: string): History {
  if (gesture !== undefined && gesture === history.gesture) return { ...history, now, future: [] }
  return { now, past: [...history.past, history.now].slice(-steps), future: [], gesture }
}

/** Selecting something is not a step. */
export const look = (history: History, fields: Partial<Omit<State, 'set'>>): History => ({ ...history, now: { ...history.now, ...fields }, gesture: undefined })

export function undo({ now, past, future }: History): History {
  const last = past.at(-1)
  return last ? { now: last, past: past.slice(0, -1), future: [now, ...future] } : { now, past, future }
}

export function redo({ now, past, future }: History): History {
  const next = future[0]
  return next ? { now: next, past: [...past, now], future: future.slice(1) } : { now, past, future }
}

// ---- problems ----

export interface Mark { isError: boolean; text: string; arena?: number; ref?: Ref }

const fieldNames: Record<string, string> = {
  playerSpawns: 'Player starts', botSpots: 'Bots', route: 'Route', name: 'Name', id: 'Name', pos: 'Place', yaw: 'Direction', pitch: 'Up and down angle',
  radius: 'Size', weight: 'How often', jitterRadius: 'Random shift', minDelayMs: 'Shortest wait', maxDelayMs: 'Longest wait', maxDistance: 'Distance',
  directions: 'Directions', styles: 'Swing', activates: 'Bots that it starts', arenas: 'Arenas',
}

/** Finds the item that a problem belongs to, and says it in the words of the page. */
export function toMark({ isError, field, message }: EditorIssue): Mark {
  const arena = /^arenas\[(\d+)\]/.exec(field)
  const item = /\.(playerSpawns|botSpots|route)\[(\d+)\]/.exec(field)
  const kind = (Object.keys(lists) as Kind[]).find(k => lists[k] === item?.[1])
  const last = field.split('.').at(-1)!
  const missing = message.includes('at least one entry') || message === 'is missing'
  const text = missing && last === 'playerSpawns' ? 'Add a player start.'
    : missing && last === 'botSpots' ? 'Add at least one bot.'
    : message.startsWith('Hold needs') ? 'Hold needs a bot that swings. Select a bot and drag an arrow out of its side.'
    : message.startsWith('Clear needs') ? 'Clear needs a route. Add the zones that the player walks through.'
    : /^arenas\[\d+\]$/.test(last) ? `${message}.` : `${fieldNames[last] ?? last} ${message}.`
  return { isError, text, ...arena && { arena: Number(arena[1]) }, ...kind && { ref: { kind, index: Number(item![2]) } } }
}
