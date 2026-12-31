import type { EditorIssue, Setting } from '../api'
import type { Point, Surface } from './surface'

// Changes to an arena set. Nothing is changed in place, and fields that this page does not know are kept.
// No React in here, so it is easy to test.

export type Side = 'left' | 'right'
export const allStyles = ['wide', 'jiggle', 'slide', 'quick', 'strafe'] as const
export type Style = typeof allStyles[number]
export interface Swing { directions: Side[]; /** Without them, the bot mixes everything that fits its place. */ styles?: Style[]; minDelayMs: number; maxDelayMs: number; maxDistance: number; afterDeathOf?: string | null }
export interface Spawn { pos: Point; yaw: number; pitch?: number }
export interface Bot { id: string; pos: Point; yaw: number; stance?: 'stand' | 'crouch'; swing?: Swing | null; jitterRadius?: number; chance?: number }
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
    stance: 'stand', swing: null, jitterRadius: 0,
  })
}

/** The bots of an arena, after a change to the names that partners wait for. */
const rewire = (bots: Bot[], leader: (id: string) => string | undefined): Bot[] => bots.map(b => {
  const old = b.swing?.afterDeathOf
  if (!b.swing || !old || leader(old) === old) return b
  return { ...b, swing: { ...b.swing, afterDeathOf: leader(old) ?? null } }
})

export const leaderOf = (bot: Bot) => bot.swing?.afterDeathOf ?? undefined

/** The bots that this one can wait for. A circle would never start. */
export function possibleLeaders(arena: Arena, bot: Bot): Bot[] {
  const bots = arena.botSpots ?? []
  const waitsFor = (from: Bot): boolean => {
    let now: Bot | undefined = from
    for (let i = 0; now && i <= bots.length; i++) {
      if (now.id === bot.id) return true
      now = bots.find(b => b.id === leaderOf(now!))
    }
    return false
  }
  return bots.filter(b => !waitsFor(b))
}

/** One arena for each player start, so that each can have its own bots. */
export function splitStarts(arena: Arena, taken: string[]): Arena[] {
  const used = new Set(taken)
  return (arena.playerSpawns ?? []).map((spawn, i) => {
    const id = i === 0 ? arena.id : freeName(`${arena.id}-2`, used)
    used.add(id)
    return { ...structuredClone(arena), id, name: i === 0 ? arena.name : `${arena.name}, start ${i + 1}`, playerSpawns: [structuredClone(spawn)] }
  })
}

/** The settings that can be added to an arena. The order of the arenas belongs to the whole session, so one arena cannot decide it. */
export const settingsToAdd = <T extends { name: string }>(settings: T[], known: object | undefined, now: object): T[] =>
  settings.filter(s => s.name !== 'shuffleArenas' && (!known || s.name in known) && !(s.name in now))

/** The game cannot hold more in one rep. */
export const mostBots = 40

/** Whether a bot may be missing in a rep, because of its own chance or that of the bot it waits for. */
export function isSometimes(bots: Bot[], bot: Bot): boolean {
  for (let b: Bot | undefined = bot, steps = 0; b && steps <= bots.length; steps++) {
    if ((b.chance ?? 1) < 1) return true
    const leader = leaderOf(b)
    b = leader ? bots.find(o => o.id === leader) : undefined
  }
  return false
}

const count = (n: number) => `${n} ${n === 1 ? 'bot' : 'bots'}`

/** What happens in one rep, in plain sentences. Without a known mode there is less to say. */
export function describe(arena: Arena, mode: string, defaults: Record<string, string>): string[] {
  const starts = arena.playerSpawns?.length ?? 0, bots = arena.botSpots ?? []
  if (starts === 0 || bots.length === 0) return []
  const value = (name: string) => Number(arena.overrides?.[name] ?? defaults[name] ?? 0)
  const lines = [starts === 1 ? 'You begin at the player start.' : `You begin at 1 of ${starts} player starts, picked at random.`]
  const partners = bots.filter(leaderOf), able = bots.filter(b => !leaderOf(b) && (mode !== 'hold' || b.swing)), still = bots.length - partners.length - able.length
  const most = value('botCount'), limited = most > 0 && able.length > most
  const all = limited ? able : [...able, ...partners], rare = all.filter(b => isSometimes(bots, b)).length, sure = all.length - rare
  if (limited) {
    lines.push(`${sure < most ? 'Up to ' : ''}${most} of ${count(all.length)} ${most === 1 ? 'plays' : 'play'}, picked at random. To use all of them, set "Most bots" to 0 below.`)
    if (rare > 0) lines.push(`${rare} of them only ${rare === 1 ? 'plays' : 'play'} sometimes, so ${rare === 1 ? 'it is' : 'they are'} picked less often.`)
  } else if (all.length > 0) {
    lines.push(rare === 0 ? (all.length === 1 ? 'The bot plays in every rep.' : `All ${all.length} bots play in every rep.`)
      : sure === 0 ? `${count(rare)} ${rare === 1 ? 'plays' : 'play'} sometimes. At least one is always there.`
      : `${count(sure)} always ${sure === 1 ? 'plays' : 'play'}, and ${rare} sometimes.`)
    if (rare === 0 && all.length > 1) lines.push('For some variety, select a bot and choose Sometimes.')
    if (all.length > mostBots) lines.push(`That is too many: one rep has at most ${mostBots} bots, so some will be missing.`)
  }
  if (still > 0) lines.push(`${still === 1 ? '1 bot never plays' : `${still} bots never play`}, because Hold needs a swing.`)
  if (mode === 'clear' && !bots.some(b => b.swing)) lines.push('No bot swings, so nobody attacks the player. About half of the bots should swing.')
  if (partners.length > 0) lines.push(limited ? `${partners.length === 1 ? '1 more bot swings' : `${partners.length} more bots swing`} when another one dies.` : `${partners.length === 1 ? '1 of them swings' : `${partners.length} of them swing`} when another one dies.`)
  if (starts > 1) lines.push(`Every start has the same bots${(arena.route?.length ?? 0) > 0 ? ' and the same route' : ''}, so all of them should make sense from each start.`)
  return lines
}

export function remove(arena: Arena, refs: Ref[]): Arena {
  const keep = <T>(kind: Kind, list: T[] | undefined) => (list ?? []).filter((_, index) => !refs.some(r => same(r, { kind, index })))
  const botSpots = keep('bot', arena.botSpots)
  const gone = (arena.botSpots ?? []).filter(b => !botSpots.includes(b)).map(b => b.id)
  return {
    ...arena, playerSpawns: keep('spawn', arena.playerSpawns), botSpots: rewire(botSpots, id => gone.includes(id) ? undefined : id),
    route: keep('zone', arena.route).map(z => z.activates?.some(a => gone.includes(a)) ? { ...z, activates: z.activates.filter(a => !gone.includes(a)) } : z),
  }
}

export function renameBot(arena: Arena, index: number, id: string): Arena {
  const old = arena.botSpots?.[index]?.id
  const next = change(arena, { kind: 'bot', index }, { id })
  return {
    ...next, botSpots: rewire(next.botSpots ?? [], l => l === old ? id : l),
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
    ...now ?? { minDelayMs: 300, maxDelayMs: 1500 },
    directions: (['left', 'right'] as const).filter(d => d === side || others.includes(d)),
    maxDistance: Math.min(1000, Math.round(distance)),
  } as Swing
}

/** Switches one style on or off. Without the last one, the bot mixes them all again. */
export function toggleStyle(styles: Style[] | undefined, style: Style): Style[] | undefined {
  const next = allStyles.filter(s => (styles ?? []).includes(s) !== (s === style))
  return next.length > 0 ? next : undefined
}

export type Clip = { kind: Kind; item: Item }[]

/** In the order of the arena, whatever was selected first. */
export const copyOf = (arena: Arena, refs: Ref[]): Clip =>
  allRefs(arena).filter(r => refs.some(x => same(x, r))).map(r => ({ kind: r.kind, item: structuredClone(itemAt(arena, r)!) }))

/** Puts copies around a point. Returns nothing when nobody could stand at one of the places. */
export function paste(arena: Arena, clip: Clip, x: number, y: number, surface: Surface, floor?: number): { arena: Arena; refs: Ref[] } | undefined {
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
  // Items from several floors stay on theirs.
  const to = new Set(clip.map(c => surface.floorOf(c.item.pos[2]))).size === 1 ? floor : undefined
  const refs: Ref[] = []
  let next = arena
  for (const { kind, item } of clip) {
    const pos = surface.closest(item.pos[0] + dx, item.pos[1] + dy, item.pos[2], to)
    if (!pos) return undefined
    const copy = { ...structuredClone(item), pos }
    if (kind === 'bot') {
      (copy as Bot).id = names.get((item as Bot).id)!
      Object.assign(copy, rewire([copy as Bot], l => names.get(l) ?? (used.has(l) ? l : undefined))[0])
    }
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
  setting.kind === 'switch' ? value === 'true' : setting.kind === 'weapon' || setting.kind === 'choice' ? value : Number(value)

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
  radius: 'Size', chance: 'Chance', jitterRadius: 'Random shift', minDelayMs: 'Shortest wait', maxDelayMs: 'Longest wait', maxDistance: 'Farthest',
  directions: 'Directions', styles: 'Swing', activates: 'Bots that it starts', afterDeathOf: 'Waiting for a death:', arenas: 'Arenas',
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
    : message.startsWith('Hold needs a swing') ? `${message}.`
    : message.startsWith('Hold needs') ? 'Hold needs a bot that swings. Select a bot and drag an arrow out of its side.'
    : message.startsWith('Clear needs') ? 'Clear needs a route. Add the zones that the player walks through.'
    : /^arenas\[\d+\]$/.test(last) ? `${message}.` : `${fieldNames[last] ?? last} ${message}.`
  return { isError, text, ...arena && { arena: Number(arena[1]) }, ...kind && { ref: { kind, index: Number(item![2]) } } }
}
