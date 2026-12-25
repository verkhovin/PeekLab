// The web API of the backend, described in docs/web-api.md. Nothing else in this folder talks to it.

export type ServerStatus = 'stopped' | 'starting' | 'ready' | 'stopping' | 'failed'
export type Values = Record<string, string>

export interface Server {
  status: ServerStatus
  problem?: string
  map?: string
  connected: boolean
  address: string
  logPath: string
  maps: string[]
}
export interface Mode { id: string; name: string; description: string; settings: Values }
export interface ArenaRef { set: string; arena: string }
export interface Session {
  mode: string
  arenas: { set: string; id: string; name: string }[]
  current?: number
  preset?: string
  changes: Values
  values: Values
  reps: number
  won: number
}
export interface Game { map: string; player: 'none' | 'noTeam' | 'ready'; modes: Mode[]; session?: Session }
/** The history has the rating before the first of its reps, and after each of them. */
export interface Rating { value: number; reps: number; history: number[]; settings: Values }
/** Modes without a rated rep are missing, and have the start rating. */
export interface Ratings { start: Rating; modes: Record<string, Rating> }
export interface Live { server: Server; game?: Game; ratings?: Ratings }

export interface Setting {
  name: string
  kind: 'whole' | 'number' | 'switch' | 'weapon'
  group: string
  label: string
  unit: string
  min: number
  max: number
  affectsDifficulty: boolean
}
export interface ArenaSet {
  id: string; name: string; author: string; map: string; mode: string; builtIn: boolean
  arenas: { id: string; name: string; spots: number; overrides: Values }[]
}
export interface Preset { id: string; name: string; mode?: string | null; settings: Values; builtIn: boolean }
export interface Issue { isError: boolean; text: string }
export interface Library { sets: ArenaSet[]; presets: Preset[]; issues: Issue[] }

export type Kind = 'arenaSet' | 'preset'
export interface ContentRef { kind: Kind; id: string }
export type ImportAction = 'add' | 'replace' | 'keepBoth' | 'skip'
export interface ImportItem extends ContentRef { name: string; map?: string; mode?: string; arenas: number; taken?: 'user' | 'builtIn' }
export interface ImportCheck {
  name: string; author: string; items: ImportItem[]; missingModes: string[]
  issues: { isError: boolean; file: string; arena?: string; field: string; message: string }[]
}

/** A sentence for the user. */
export class Problem extends Error {}

const local = '/api/servers/local'

async function send(path: string, body: unknown = {}): Promise<Response> {
  let answer: Response
  try {
    answer = await fetch(path, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) })
  } catch {
    throw new Problem('PeekLab is not running any more. Start it again.')
  }
  if (answer.ok) return answer
  if (answer.status === 409) throw new Problem(((await answer.json()) as { problem: string }).problem)
  if (answer.status === 413) throw new Problem('This file is too large.')
  throw new Problem(answer.status === 401 ? await answer.text() : `Something went wrong (${answer.status}).`)
}

async function get<T>(path: string): Promise<T> {
  const answer = await fetch(path)
  if (!answer.ok) throw new Problem(`Could not load ${path} (${answer.status}).`)
  return (await answer.json()) as T
}

export const api = {
  settings: () => get<Setting[]>('/api/settings'),
  weapons: () => get<string[]>('/api/weapons'),
  library: () => get<Library>('/api/library'),

  startServer: (map: string) => send(`${local}/start`, { map }),
  stopServer: () => send(`${local}/stop`),

  startPractice: (mode: string, arenas: ArenaRef[], preset: string | null, settings: Values) =>
    send(`${local}/practice/start`, { mode, arenas, preset, settings }),
  practice: (action: 'stop' | 'next' | 'prev' | 'restart') => send(`${local}/practice/${action}`),
  repeat: (times: number) => send(`${local}/practice/repeat`, { times }),
  set: (name: string, value: string) => send(`${local}/practice/set`, { name, value }),
  reset: (name: string | null) => send(`${local}/practice/reset`, { name }),
  preset: (id: string | null) => send(`${local}/practice/preset`, { id }),

  check: async (file: string, text: string) => (await (await send('/api/library/check', { file, text })).json()) as ImportCheck,
  import: (file: string, text: string, choices: (ContentRef & { action: ImportAction })[]) => send('/api/library/import', { file, text, choices }),
  copy: (item: ContentRef) => send('/api/library/copy', item),
  delete: (item: ContentRef) => send('/api/library/delete', item),
  async export(items: ContentRef[], name: string, author: string) {
    const answer = await send('/api/library/export', { items, name, author })
    const file = /filename="?([^";]+)/.exec(answer.headers.get('Content-Disposition') ?? '')?.[1] ?? 'arenas.peeklab.json'
    return { file, data: await answer.blob() }
  },
}

/** Calls back at every change. The browser connects again by itself. Returns how to stop. */
export function listen(on: { state(live: Live): void; library(): void; lost(): void }): () => void {
  const source = new EventSource('/api/live')
  source.addEventListener('state', e => on.state(JSON.parse(e.data as string) as Live))
  source.addEventListener('library', () => on.library())
  source.onerror = () => on.lost()
  return () => source.close()
}
