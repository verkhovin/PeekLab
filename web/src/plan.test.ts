import { expect, test } from 'vitest'
import type { ArenaSet, Setting } from './api'
import { byMode, mapName, activeChanges, baseValue, chosen, difficultyOf, emptyPlan, follow, graph, resultText, parse, presetsFor, readPlan, toggle, usableChanges, withLevel } from './plan'

const set = (id: string, ...arenas: string[]): ArenaSet =>
  ({ id, name: id, author: '', map: 'de_mirage', mode: 'hold', builtIn: false, canEdit: true, arenas: arenas.map(a => ({ id: a, name: a, spots: 1, overrides: {}, playerSpawns: [], botSpots: [], route: [] })) })
const sets = [set('s', 'a', 'b'), set('t', 'a')]
const whole: Setting = { name: 'x', kind: 'whole', group: '', label: '', unit: '', min: 1, max: 9, affectsDifficulty: true, help: '' }

test('everything is chosen until the player chooses', () => {
  expect(chosen(emptyPlan, sets)).toHaveLength(3)
  expect(chosen(toggle(emptyPlan, sets, ['s/a']), sets)).toEqual([{ set: 's', arena: 'b' }, { set: 't', arena: 'a' }])
})

test('a group is filled first and then emptied', () => {
  const one = { ...emptyPlan, arenas: ['s/a'] }
  const all = toggle(one, sets, ['s/a', 's/b'])
  expect(all.arenas).toEqual(['s/a', 's/b'])
  expect(toggle(all, sets, ['s/a', 's/b']).arenas).toEqual([])
})

test('deleted arenas are forgotten', () => {
  expect(chosen({ ...emptyPlan, arenas: ['s/a', 'gone/x'] }, sets)).toEqual([{ set: 's', arena: 'a' }])
})

test('on another map all arenas count again, but choosing none stays none', () => {
  expect(chosen({ ...emptyPlan, arenas: ['gone/x'] }, sets)).toHaveLength(3)
  expect(chosen({ ...emptyPlan, arenas: [] }, sets)).toEqual([])
})

test('a damaged saved plan is ignored', () => {
  expect(readPlan(null)).toEqual(emptyPlan)
  expect(readPlan('{')).toEqual(emptyPlan)
  expect(readPlan('{"arenas":5,"changes":null}')).toEqual({ mode: '', arenas: null, rated: true, preset: 'normal', changes: {} })
})

test('numbers are checked', () => {
  expect(parse(whole, ' 5 ')).toBe('5')
  for (const bad of ['', '0', '10', '1.5', '-1', 'x', '1e1']) expect(parse(whole, bad)).toBeNull()
  expect(parse({ ...whole, kind: 'number' }, '1,5')).toBe('1.5')
})

test('presets and defaults', () => {
  const preset = { id: 'p', name: 'p', mode: 'repeek', settings: { a: '2' }, builtIn: false }
  expect(presetsFor([preset], 'hold')).toHaveLength(0)
  expect(presetsFor([{ ...preset, mode: null }], 'hold')).toHaveLength(1)
  expect(baseValue('a', { a: '1' }, preset)).toBe('2')
  expect(baseValue('a', { a: '1' }, undefined)).toBe('1')
  expect(usableChanges({ a: '1', b: '2' }, { a: '0' })).toEqual({ a: '1' })
})

test('my rating is the first choice, with its own values for each mode', () => {
  const rating = (value: number) => ({ value, reps: 0, history: [], settings: { a: String(value) } })
  const ratings = { start: rating(1000), modes: { hold: rating(1200) } }
  const normal = { id: 'normal', name: 'Normal', settings: {}, builtIn: true }
  expect(difficultyOf(emptyPlan, [normal], ratings, 'hold')?.settings.a).toBe('1200')
  expect(difficultyOf(emptyPlan, [normal], ratings, 'clear')?.settings.a).toBe('1000')
  expect(difficultyOf(emptyPlan, [normal], undefined, 'hold')).toBe(normal)
  expect(difficultyOf({ ...emptyPlan, rated: false }, [normal], ratings, 'hold')).toBe(normal)
})

test('custom changes wait while the rating is on', () => {
  const settings = [{ ...whole, name: 'aim' }, { ...whole, name: 'order', affectsDifficulty: false }]
  const custom = { ...emptyPlan, rated: false, preset: 'hard', changes: { aim: '1', order: '2' } }
  expect(activeChanges(custom, false, settings)).toEqual({ aim: '1', order: '2' })
  expect(activeChanges(custom, true, settings)).toEqual({ order: '2' })
  const playing = follow(custom, 'rating', { order: '3' }, settings)
  expect(playing).toMatchObject({ rated: true, preset: 'hard', changes: { aim: '1', order: '3' } })
  expect(follow(playing, 'easy', {}, settings)).toMatchObject({ rated: false, preset: 'easy', changes: {} })
})

test('a level replaces changes to its own values only', () => {
  const plan = { ...emptyPlan, changes: { aim: '1', bots: '2' } }
  expect(withLevel(plan, { id: 'hard', name: 'Hard', settings: { aim: '0' }, builtIn: true })).toMatchObject({ rated: false, preset: 'hard', changes: { bots: '2' } })
})

test('results of an arena are short, and longer on hover', () => {
  expect(resultText(undefined).short).toBe('not played')
  expect(resultText({ reps: 1, recent: [false] })).toEqual({ short: '0 of 1 won', long: 'You lost your only rep here.' })
  expect(resultText({ reps: 3, recent: [true, false, true] }).long).toBe('You won 2 of 3 reps here.')
  expect(resultText({ reps: 57, recent: [true, false] }).long).toBe('You won 1 of the last 2 reps here. You have played 57 in total.')
})

test('the graph fills its box, and small changes look small', () => {
  expect(graph([1000, 1200], 100, 50, 5)).toEqual([{ x: 5, y: 45 }, { x: 95, y: 5 }])
  expect(graph([1000, 1010], 100, 50, 5)).toEqual([{ x: 5, y: 27 }, { x: 95, y: 23 }])
  expect(graph([1000], 100, 50, 5)).toEqual([{ x: 5, y: 25 }])
})

test('arena sets are grouped by mode, with the own ones first', () => {
  const all = [{ ...set('built'), builtIn: true }, set('mine'), { ...set('mod'), mode: 'other' }]
  expect(byMode(all, [{ id: 'clear' }, { id: 'hold' }]).map(g => [g.mode, g.sets.map(s => s.id)])).toEqual([['clear', []], ['hold', ['mine', 'built']], ['other', ['mod']]])
})

test('map names are easy to read', () => {
  expect(['de_dust2', 'de_ancient_night', 'cs_office'].map(mapName)).toEqual(['Dust 2', 'Ancient night', 'Office'])
})
