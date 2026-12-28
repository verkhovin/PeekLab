import type { ArenaRef, ArenaResults, ArenaSet, Preset, Ratings, Server, Setting, Values } from './api'

// What the player prepared on the Practice page. No React in here, so it is easy to test.

export interface Plan {
  mode: string
  /** "set/arena". Null means that nothing was chosen yet, so all arenas count. */
  arenas: string[] | null
  /** The bots follow the rating. The two fields below then wait until the player goes back to Custom. */
  rated: boolean
  preset: string | null
  changes: Values
}

export const emptyPlan: Plan = { mode: '', arenas: null, rated: true, preset: 'normal', changes: {} }

export const key = (set: string, arena: string) => `${set}/${arena}`

export function readPlan(text: string | null): Plan {
  try {
    const saved = JSON.parse(text ?? '') as Partial<Plan>
    return {
      mode: typeof saved.mode === 'string' ? saved.mode : '',
      arenas: Array.isArray(saved.arenas) ? saved.arenas.filter(a => typeof a === 'string') : null,
      rated: saved.rated !== false,
      preset: typeof saved.preset === 'string' ? saved.preset : 'normal',
      changes: typeof saved.changes === 'object' && saved.changes !== null ? saved.changes : {},
    }
  } catch {
    return emptyPlan
  }
}

export const setsFor = (sets: ArenaSet[], mode: string, map: string) => sets.filter(s => s.mode === mode && s.map === map)

/** The arena sets of each mode, in the order of the modes. The player's own come first. Modes that are not installed come last. */
export function byMode(sets: ArenaSet[], modes: { id: string }[]): { mode: string; sets: ArenaSet[] }[] {
  const ids = [...new Set([...modes.map(m => m.id), ...sets.map(s => s.mode)])]
  return ids.map(mode => ({ mode, sets: sets.filter(s => s.mode === mode).sort((a, b) => Number(a.builtIn) - Number(b.builtIn)) }))
}

export const presetsFor = (presets: Preset[], mode: string) => presets.filter(p => !p.mode || p.mode === mode)

/** The chosen arenas that still exist. When none does, for example on another map, all count again. */
export function chosen(plan: Plan, sets: ArenaSet[]): ArenaRef[] {
  const all = sets.flatMap(s => s.arenas.map(a => ({ set: s.id, arena: a.id })))
  if (!plan.arenas?.length) return plan.arenas === null ? all : []
  const kept = all.filter(a => plan.arenas!.includes(key(a.set, a.arena)))
  return kept.length > 0 ? kept : all
}

/** Adds the arenas when at least one is missing, or else removes them. */
export function toggle(plan: Plan, sets: ArenaSet[], keys: string[]): Plan {
  const now = new Set(chosen(plan, sets).map(a => key(a.set, a.arena)))
  const add = keys.some(k => !now.has(k))
  for (const k of keys) if (add) now.add(k); else now.delete(k)
  return { ...plan, arenas: [...now] }
}

/** How the last reps in an arena went, in words. */
export function resultText(results: ArenaResults | undefined): { short: string; long: string } {
  if (!results?.recent.length) return { short: 'not played', long: 'You have not played this arena yet.' }
  const won = results.recent.filter(w => w).length, last = results.recent.length
  return {
    short: `${won} of ${last} won`,
    long: last === 1 ? `You ${won ? 'won' : 'lost'} your only rep here.`
      : `You won ${won} of ${results.reps > last ? `the last ${last}` : last} reps here.${results.reps > last ? ` You have played ${results.reps} in total.` : ''}`,
  }
}

export const ratingOf = (ratings: Ratings, mode: string) => ratings.modes[mode] ?? ratings.start

/** The rating looks like a preset whose values change after each rep. */
export const ratingPreset = (ratings: Ratings, mode: string): Preset =>
  ({ id: 'rating', name: 'My rating', settings: ratingOf(ratings, mode).settings, builtIn: true })

/** The chosen difficulty. Normal takes the place of what does not exist any more. */
export function difficultyOf(plan: Plan, presets: Preset[], ratings: Ratings | undefined, mode: string): Preset | undefined {
  if (plan.rated && ratings) return ratingPreset(ratings, mode)
  return plan.preset === null ? undefined : presets.find(p => p.id === plan.preset) ?? presets.find(p => p.id === 'normal')
}

const split = (changes: Values, settings: Setting[]) => {
  const hard = new Set(settings.filter(s => s.affectsDifficulty).map(s => s.name))
  const part = (want: boolean): Values => Object.fromEntries(Object.entries(changes).filter(([name]) => hard.has(name) === want))
  return { difficulty: part(true), other: part(false) }
}

/** What counts now. With the rating, changes to the difficulty only wait. */
export const activeChanges = (plan: Plan, rated: boolean, settings: Setting[]): Values => rated ? split(plan.changes, settings).other : plan.changes

/** Takes over what the running session uses, and keeps what waits for Custom. */
export function follow(plan: Plan, preset: string | null, changes: Values, settings: Setting[]): Plan {
  if (preset !== 'rating') return { ...plan, rated: false, preset, changes }
  return { ...plan, rated: true, changes: { ...split(plan.changes, settings).difficulty, ...split(changes, settings).other } }
}

/** Choosing a level gives exactly that level, so earlier changes to its values go away. The game does the same. */
export const withLevel = (plan: Plan, preset: Preset): Plan =>
  ({ ...plan, rated: false, preset: preset.id, changes: Object.fromEntries(Object.entries(plan.changes).filter(([name]) => !(name in preset.settings))) })

/** Points of a line graph. It covers at least 100 rating points, so that small changes look small. */
export function graph(values: number[], width: number, height: number, edge = 6): { x: number; y: number }[] {
  const [low, high] = [Math.min(...values), Math.max(...values)]
  const middle = (low + high) / 2, range = Math.max(100, high - low)
  return values.map((v, i) => ({
    x: Math.round((edge + (values.length > 1 ? i / (values.length - 1) : 0) * (width - 2 * edge)) * 10) / 10,
    y: Math.round((height / 2 - (v - middle) / range * (height - 2 * edge)) * 10) / 10,
  }))
}

/** The value that a setting has without the player's change. */
export const baseValue = (name: string, defaults: Values, preset: Preset | undefined) => preset?.settings[name] ?? defaults[name] ?? ''

/** Only the changes that the mode knows, so that an old change never blocks the start. */
export const usableChanges = (changes: Values, defaults: Values): Values =>
  Object.fromEntries(Object.entries(changes).filter(([name]) => name in defaults))

/** Checks what was typed. Returns the text to send, or null when it is not allowed. */
export function parse(setting: Setting, typed: string): string | null {
  const text = typed.trim().replace(',', '.')
  if (!/^\d+(\.\d+)?$/.test(text)) return null
  const n = Number(text)
  if (n < setting.min || n > setting.max || (setting.kind === 'whole' && !Number.isInteger(n))) return null
  return String(n)
}

const weaponNames: Record<string, string> = {
  ak47: 'AK-47', m4a1: 'M4A4', m4a1_silencer: 'M4A1-S', aug: 'AUG', sg556: 'SG 553', famas: 'FAMAS', galilar: 'Galil AR', awp: 'AWP', ssg08: 'SSG 08',
  scar20: 'SCAR-20', g3sg1: 'G3SG1', glock: 'Glock-18', usp_silencer: 'USP-S', hkp2000: 'P2000', p250: 'P250', fiveseven: 'Five-SeveN', tec9: 'Tec-9',
  cz75a: 'CZ75-Auto', elite: 'Dual Berettas', deagle: 'Desert Eagle', revolver: 'R8 Revolver', mac10: 'MAC-10', mp9: 'MP9', mp7: 'MP7', mp5sd: 'MP5-SD',
  ump45: 'UMP-45', p90: 'P90', bizon: 'PP-Bizon', nova: 'Nova', xm1014: 'XM1014', mag7: 'MAG-7', sawedoff: 'Sawed-Off', m249: 'M249', negev: 'Negev',
}
export const weaponName = (id: string) => weaponNames[id] ?? id

export const isOff = (server: Server) => server.status === 'stopped' || server.status === 'failed'

/** The map that the server has or gets, or the player's choice while it is off. Empty when there is none. */
export const mapOf = (server: Server, choice: string) =>
  isOff(server) ? (server.maps.includes(choice) ? choice : '') : server.nextMap ?? server.map ?? ''

export const mapName = (map: string) => {
  const name = map.replace(/^(de|cs)_/, '').replaceAll('_', ' ').replace(/([a-z])(\d)/, '$1 $2')
  return name.charAt(0).toUpperCase() + name.slice(1)
}
