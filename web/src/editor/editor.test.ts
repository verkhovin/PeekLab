import { expect, test } from 'vitest'
import type { MapInfo } from '../api'
import { add, change, copyOf, degrees, describe, edit, freeName, look, moveZone, paste, place, possibleLeaders, redo, remove, renameBot, shift, sideways, splitStarts, start, swingTo, toggleStyle, toId, toMark, undo, type Arena, type Bot, type SetFile } from './model'
import { Surface } from './surface'

/** A ramp from 0 to 100, a flat floor above its left half, and a second area far away. */
const info: MapInfo = {
  id: 'test', x: 0, y: 0, size: 0, floors: [{ name: '', min: 150, max: 1000, hasPicture: false }, { name: 'lower', min: -1000, max: 150, hasPicture: false }],
  corners: [0, 0, 0, 1000, 0, 100, 1000, 1000, 100, 0, 1000, 0, 0, 0, 200, 500, 0, 200, 500, 1000, 200, 0, 1000, 200, 3000, 0, 5, 3100, 0, 5, 3000, 100, 5],
  shapes: [[0, 1, 2, 3], [4, 5, 6, 7], [8, 9, 10]],
}
const surface = new Surface(info)
const bot = (id: string, x = 600, y = 500): Bot => ({ id, pos: [x, y, 60], yaw: 0, swing: null })
const arena: Arena = { id: 'a', name: 'A', playerSpawns: [{ pos: [900, 500, 90], yaw: 0 }], botSpots: [bot('x'), bot('y', 700)], route: [{ pos: [800, 500, 80], radius: 50, activates: ['x', 'y'] }], overrides: {} }

test('heights come from the surface, from high to low', () => {
  expect(surface.at(800, 300)).toEqual([[800, 300, 80]])
  expect(surface.at(250, 300)).toEqual([[250, 300, 200], [250, 300, 25]])
  expect(surface.at(2000, 300)).toEqual([])
  expect(surface.closest(250, 300, 40)).toEqual([250, 300, 25])
  expect(surface.floorOf(200)).toBe(0)
  expect(surface.floorOf(25)).toBe(1)
})

test('a click just next to the surface moves onto it', () => {
  expect(surface.at(1010, 300)).toEqual([[1000, 300, 100]])
  expect(surface.at(1017, 300)).toEqual([])
  // Also from the next cell of the grid.
  expect(surface.at(-10, 300).map(p => p[2])).toEqual([200, 0])
})

test('new bots look at the player and get a free name', () => {
  const { arena: next, ref } = place(arena, 'bot', [900, 900, 90])
  expect(ref).toEqual({ kind: 'bot', index: 2 })
  expect(next.botSpots![2]).toMatchObject({ id: 'bot-1', yaw: -90 })
  expect(freeName('bot-1', ['bot-1', 'bot-2'])).toBe('bot-3')
  expect(freeName('ramp', ['ramp'])).toBe('ramp-2')
  expect(arena.botSpots).toHaveLength(2)
})

test('moving keeps the floor, and stops where nobody can stand', () => {
  const low = change(arena, { kind: 'bot', index: 0 }, { pos: [450, 500, 45] })
  expect(shift(low, [{ kind: 'bot', index: 0 }], -100, 0, surface)!.botSpots![0]!.pos).toEqual([350, 500, 35])
  expect(shift(low, [{ kind: 'bot', index: 0 }, { kind: 'bot', index: 1 }], 500, 0, surface)).toBeUndefined()
})

test('unknown fields survive every change', () => {
  const odd = { ...arena, future: 1, botSpots: [{ ...bot('x'), later: 2 } as Bot] } as Arena
  const next = renameBot(shift(odd, [{ kind: 'bot', index: 0 }], 5, 5, surface)!, 0, 'z')
  expect(next).toMatchObject({ future: 1, botSpots: [{ id: 'z', later: 2 }] })
})

test('zones follow the names of their bots', () => {
  expect(renameBot(arena, 0, 'z').route![0]!.activates).toEqual(['z', 'y'])
  expect(remove(arena, [{ kind: 'bot', index: 0 }]).route![0]!.activates).toEqual(['y'])
  const two = add(arena, 'zone', { pos: [0, 0, 0], radius: 10 }).arena
  expect(moveZone(two, 1, -1).route!.map(z => z.radius)).toEqual([10, 50])
})

test('swings go sideways, and disappear when they are very short', () => {
  expect(sideways(0, 'left').map(Math.round)).toEqual([0, 1])
  expect(sideways(90, 'right').map(Math.round)).toEqual([1, 0])
  const one = swingTo(bot('x'), 'right', 80.4)!
  expect(one).toMatchObject({ directions: ['right'], maxDistance: 80, styles: ['wide'] })
  const both = swingTo({ ...bot('x'), swing: one }, 'left', 5000)!
  expect(both).toMatchObject({ directions: ['left', 'right'], maxDistance: 1000 })
  expect(swingTo({ ...bot('x'), swing: both }, 'left', 3)).toMatchObject({ directions: ['right'] })
  expect(swingTo({ ...bot('x'), swing: one }, 'right', -20)).toBeNull()
})

test('a swing keeps at least one style', () => {
  expect(toggleStyle(['jiggle', 'wide'], 'slide')).toEqual(['wide', 'jiggle', 'slide'])
  expect(toggleStyle(['wide', 'jiggle'], 'wide')).toEqual(['jiggle'])
  expect(toggleStyle(['slide'], 'slide')).toEqual(['slide'])
})

test('copies get new names and wake each other', () => {
  const clip = copyOf(arena, [{ kind: 'bot', index: 0 }, { kind: 'zone', index: 0 }])
  const { arena: next, refs } = paste(arena, clip, 700, 200, surface)!
  expect(next.botSpots!.map(b => b.id)).toEqual(['x', 'y', 'x-2'])
  expect(next.route![1]!.activates).toEqual(['x-2', 'y'])
  expect(next.route![1]!.pos).toEqual([800, 200, 80])
  expect(refs).toHaveLength(2)
  expect(paste(arena, clip, 2000, 200, surface)).toBeUndefined()
  // In another arena, the other bot does not exist.
  expect(paste({ id: 'b', name: 'B' }, clip, 700, 200, surface)!.arena.route![0]!.activates).toEqual(['x'])
})

const swing = { directions: ['left' as const], styles: ['wide' as const], minDelayMs: 0, maxDelayMs: 1, maxDistance: 50 }
const pair: Arena = { ...arena, botSpots: [{ ...bot('x'), swing }, { ...bot('y'), swing: { ...swing, afterDeathOf: 'x' } }] }

test('a partner follows the name of its leader', () => {
  const leader = (a: Arena, i: number) => a.botSpots![i]!.swing!.afterDeathOf
  expect(leader(renameBot(pair, 0, 'z'), 1)).toBe('z')
  expect(leader(remove(pair, [{ kind: 'bot', index: 0 }]), 0)).toBeNull()
  const both = paste(pair, copyOf(pair, [{ kind: 'bot', index: 0 }, { kind: 'bot', index: 1 }]), 700, 200, surface)!.arena
  expect(leader(both, 3)).toBe('x-2')
  const alone = copyOf(pair, [{ kind: 'bot', index: 1 }])
  expect(leader(paste(pair, alone, 700, 200, surface)!.arena, 2)).toBe('x')
  expect(leader(paste({ id: 'b', name: 'B' }, alone, 700, 200, surface)!.arena, 0)).toBeNull()
  // x cannot wait for y, because y waits for x.
  expect(possibleLeaders(pair, pair.botSpots![0]!)).toEqual([])
  expect(possibleLeaders(pair, pair.botSpots![1]!).map(b => b.id)).toEqual(['x'])
})

test('a rep is described in words', () => {
  const settings = { botCount: '4', spotShare: '0.7' }
  expect(describe(pair, 'hold', settings)).toEqual(['You begin at the player start.', 'The bot plays.', '1 more bot swings when another one dies.'])
  const starts = { ...arena, playerSpawns: [...arena.playerSpawns!, ...arena.playerSpawns!] }
  expect(describe(starts, 'clear', settings)).toEqual(['You begin at 1 of 2 player starts, picked at random.', 'About 1 of 2 bots play. The other one is left out at random in each rep, most often where many stand close together.',
    'To be sure of a bot, select it and choose Always.', 'To use all of them, set "Share of bots that play" to 1 below.',
    'No bot swings, so nobody attacks the player. About half of the bots should swing.',
    'Every start has the same bots and the same route, so all of them should make sense from each start.'])
  expect(describe(arena, 'hold', settings)[1]).toBe('2 bots never play, because Hold needs a swing.')
  expect(describe({ ...arena, overrides: { botCount: 1 } }, 'repeek', settings)[1]).toBe('1 of 2 bots plays, picked at random.')
  const clear = (fields: object, bots = arena.botSpots!) => describe({ ...arena, botSpots: bots, ...fields }, 'clear', settings)
  expect(clear({ overrides: { spotShare: 1 } })[1]).toBe('All 2 bots play in every rep.')
  expect(clear({}, [{ ...arena.botSpots![0]!, always: true }, arena.botSpots![1]!])[2]).toBe('1 always plays.')
  const many = Array.from({ length: 40 }, (_, i) => ({ ...arena.botSpots![0]!, id: `m-${i}` }))
  expect(clear({ overrides: { spotShare: 1 } }, many)[1]).toContain('About 30 of 40 bots play. The other 10 are')
  expect(clear({}, many)[3]).toBe('One rep has at most 30 bots.')
  expect(describe({ id: 'e', name: 'E' }, 'hold', settings)).toEqual([])
})

test('player starts can become arenas of their own', () => {
  const two = { ...arena, playerSpawns: [arena.playerSpawns![0]!, { pos: [1, 2, 3] as [number, number, number], yaw: 5 }] }
  const parts = splitStarts(two, ['a', 'a-2'])
  expect(parts.map(p => [p.id, p.playerSpawns!.length, p.botSpots!.length])).toEqual([['a', 1, 2], ['a-3', 1, 2]])
  expect(parts[1]!.playerSpawns![0]!.yaw).toBe(5)
})

test('undo goes back 100 steps, and one drag is one step', () => {
  const set = { id: 's', name: '0', map: 'm', mode: 'hold', arenas: [arena] } as SetFile
  let h = start(set)
  for (let i = 1; i <= 120; i++) h = edit(h, { ...h.now, set: { ...set, name: `${i}` } })
  for (let i = 0; i < 5; i++) h = edit(h, { ...h.now, set: { ...set, name: `drag ${i}` } }, 'drag-1')
  h = undo(h)
  expect(h.now.set.name).toBe('120')
  for (let i = 0; i < 100; i++) h = undo(h)
  expect(h.now.set.name).toBe('20')
  for (let i = 0; i < 101; i++) h = redo(h)
  expect(h.now.set.name).toBe('drag 4')
  expect(redo(h).now).toBe(h.now)
  h = edit(look(undo(h), { refs: [] }), { ...h.now, set })
  expect(h.future).toEqual([])
  expect(undo(start(set)).now.set).toBe(set)
})

test('problems find their item', () => {
  const mark = (field: string, message: string) => toMark({ isError: true, field, message })
  expect(mark('arenas[1].botSpots[2].swing.minDelayMs', '9 is above maxDelayMs, 5')).toEqual({ isError: true, arena: 1, ref: { kind: 'bot', index: 2 }, text: 'Shortest wait 9 is above maxDelayMs, 5.' })
  expect(mark('arenas[0].playerSpawns', 'needs at least one entry')).toEqual({ isError: true, arena: 0, text: 'Add a player start.' })
  expect(mark('arenas[0]', 'Clear needs a route').text).toMatch(/^Clear needs a route\./)
  expect(mark('name', 'is missing')).toEqual({ isError: true, text: 'Name is missing.' })
})

test('names become ids', () => {
  expect(toId('  A Site: Ramp! ')).toBe('a-site-ramp')
  expect(toId('***')).toBe('')
  expect([degrees(181), degrees(-180), degrees(540), degrees(-90.4)]).toEqual([-179, 180, 180, -90])
})
