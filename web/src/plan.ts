import type { ArenaRef, ArenaSet, Preset, Ratings, Setting, Values } from './api'

// What the player prepared on the Practice page. No React in here, so it is easy to test.

export interface Plan {
  mode: string
  /** "set/arena". Null means that nothing was chosen yet, so all arenas count. */
  arenas: string[] | null
  preset: string | null
  changes: Values
}

export const emptyPlan: Plan = { mode: '', arenas: null, preset: 'rating', changes: {} }

export const key = (set: string, arena: string) => `${set}/${arena}`

export function readPlan(text: string | null): Plan {
  try {
    const saved = JSON.parse(text ?? '') as Partial<Plan>
    return {
      mode: typeof saved.mode === 'string' ? saved.mode : '',
      arenas: Array.isArray(saved.arenas) ? saved.arenas.filter(a => typeof a === 'string') : null,
      preset: typeof saved.preset === 'string' ? saved.preset : null,
      changes: typeof saved.changes === 'object' && saved.changes !== null ? saved.changes : {},
    }
  } catch {
    return emptyPlan
  }
}

export const setsFor = (sets: ArenaSet[], mode: string, map: string) => sets.filter(s => s.mode === mode && s.map === map)

export const presetsFor = (presets: Preset[], mode: string) => presets.filter(p => !p.mode || p.mode === mode)

/** The chosen arenas that still exist. */
export function chosen(plan: Plan, sets: ArenaSet[]): ArenaRef[] {
  const all = sets.flatMap(s => s.arenas.map(a => ({ set: s.id, arena: a.id })))
  return plan.arenas === null ? all : all.filter(a => plan.arenas!.includes(key(a.set, a.arena)))
}

/** Adds the arenas when at least one is missing, or else removes them. */
export function toggle(plan: Plan, sets: ArenaSet[], keys: string[]): Plan {
  const now = new Set(chosen(plan, sets).map(a => key(a.set, a.arena)))
  const add = keys.some(k => !now.has(k))
  for (const k of keys) if (add) now.add(k); else now.delete(k)
  return { ...plan, arenas: [...now] }
}

export const ratingOf = (ratings: Ratings, mode: string) => ratings.modes[mode] ?? ratings.start

/** The rating looks like a preset whose values change after each rep. */
export const ratingPreset = (ratings: Ratings, mode: string): Preset =>
  ({ id: 'rating', name: 'My rating', settings: ratingOf(ratings, mode).settings, builtIn: true })

/** The chosen difficulty. Normal takes the place of the rating when there is none. */
export function difficultyOf(plan: Plan, presets: Preset[], ratings: Ratings | undefined, mode: string): Preset | undefined {
  if (plan.preset !== 'rating') return presets.find(p => p.id === plan.preset)
  return ratings ? ratingPreset(ratings, mode) : presets.find(p => p.id === 'normal')
}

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

export const mapName = (map: string) => {
  const name = map.replace(/^(de|cs)_/, '').replaceAll('_', ' ')
  return name.charAt(0).toUpperCase() + name.slice(1)
}
