// The web API of the backend, described in docs/web-api.md. Nothing else in this folder talks to it.
import type { Bot, Spawn, Zone } from './editor/model'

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
  /** The map that is loading while the server keeps running. */
  nextMap?: string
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
/** Whether the last reps in an arena were won, oldest first. Reps counts all of them. */
export interface ArenaResults { reps: number; recent: boolean[] }
/** Making the practice server, or bringing it up to date. Updating and restarting are about PeekLab itself. */
export interface Setup { status: 'running' | 'failed' | 'needsGame' | 'updating' | 'restarting'; title: string; step?: string; percent: number; problem?: string }
/** Results are by "set/arena". Setup is there only while the practice server cannot be used. */
export interface Live { server: Server; game?: Game; ratings?: Ratings; results: Record<string, ArenaResults>; setup?: Setup; version: string }

export interface Setting {
  name: string
  kind: 'whole' | 'number' | 'switch' | 'weapon' | 'choice'
  group: string
  label: string
  unit: string
  min: number
  max: number
  affectsDifficulty: boolean
  /** What it does, when the label is not enough. */
  help: string
  /** Only for a choice. */
  options?: { value: string; label: string }[] | null
}
export interface ArenaSet {
  id: string; name: string; author: string; map: string; mode: string; builtIn: boolean
  /** Otherwise the editor opens a copy. */
  canEdit: boolean
  /** The places are only what a preview needs. The editor opens the whole file. */
  arenas: { id: string; name: string; spots: number; overrides: Values; playerSpawns: Spawn[]; botSpots: Bot[]; route: Zone[] }[]
}
export interface Preset { id: string; name: string; mode?: string | null; settings: Values; builtIn: boolean }
export interface Issue { isError: boolean; text: string }
/** Unsaved work of the editor. It has the ID of the set that it becomes. */
export interface Draft { id: string; name: string; map: string; mode: string; arenas: number; isNew: boolean }
export interface Library { sets: ArenaSet[]; presets: Preset[]; issues: Issue[]; drafts: Draft[] }

/** A map seen from above. The pictures start at x, y in the game and are as wide and high as size. */
export interface MapInfo {
  id: string; x: number; y: number; size: number
  floors: { name: string; min: number; max: number; hasPicture: boolean }[]
  /** x, y, z, x, y, z, and so on. */
  corners: number[]
  /** Where somebody can walk. Each shape is a list of corners. */
  shapes: number[][]
}
export interface EditorIssue { isError: boolean; arena?: string; field: string; message: string }
/** The JSON can have fields that this page does not know. They must survive. */
export interface EditorFile { json: unknown; isDraft: boolean; copyOf?: string; issues: EditorIssue[] }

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

async function send(path: string, body: unknown = {}, more: RequestInit = {}): Promise<Response> {
  let answer: Response
  try {
    answer = await fetch(path, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body), ...more })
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
  if (answer.status === 409) throw new Problem(((await answer.json()) as { problem: string }).problem)
  if (!answer.ok) throw new Problem(`Could not load ${path} (${answer.status}).`)
  return (await answer.json()) as T
}

export const api = {
  settings: () => get<Setting[]>('/api/settings'),
  weapons: () => get<string[]>('/api/weapons'),
  library: () => get<Library>('/api/library'),

  /** The modes that come with PeekLab. Known without a server. */
  modes: () => get<Mode[]>('/api/modes'),

  map: (id: string) => get<MapInfo>(`/api/maps/${id}`),
  picture: (id: string, floor: number) => `/api/maps/${id}/floors/${floor}`,
  newArenas: async (map: string, mode: string, name: string, author: string) => (await (await send('/api/editor/new', { map, mode, name, author })).json()) as EditorFile,
  openArenas: async (id: string) => (await (await send('/api/editor/open', { id })).json()) as EditorFile,
  /** @param leaving The page is about to close, and the browser finishes the request. It does that only for small ones. */
  keepDraft: async (text: string, leaving = false) => ((await (await send('/api/editor/keep', { text }, { keepalive: leaving && text.length < 50_000 })).json()) as { issues: EditorIssue[] }).issues,
  saveArenas: (text: string) => send('/api/editor/save', { text }),
  discardDraft: (id: string) => send('/api/editor/discard', { id }),

  startServer: (map: string) => send(`${local}/start`, { map }),
  changeMap: (map: string) => send(`${local}/map`, { map }),
  stopServer: () => send(`${local}/stop`),
  /** Sets up the practice server again. The progress comes with the live state. */
  repair: () => send(`${local}/repair`),
  /** Opens a window of Windows on this PC, and answers when it is closed. */
  findGame: () => send(`${local}/find-game`),
  quit: () => send('/api/quit'),
  skipUpdate: () => send('/api/update/skip'),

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
