import { expect, test } from 'vitest'
import type { ArenaSet, Setting } from './api'
import { baseValue, chosen, difficultyOf, emptyPlan, graph, parse, presetsFor, readPlan, toggle, usableChanges } from './plan'

const set = (id: string, ...arenas: string[]): ArenaSet =>
  ({ id, name: id, author: '', map: 'de_mirage', mode: 'hold', builtIn: false, arenas: arenas.map(a => ({ id: a, name: a, spots: 1, overrides: {} })) })
const sets = [set('s', 'a', 'b'), set('t', 'a')]
const whole: Setting = { name: 'x', kind: 'whole', group: '', label: '', unit: '', min: 1, max: 9, affectsDifficulty: true }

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

test('a damaged saved plan is ignored', () => {
  expect(readPlan(null)).toEqual(emptyPlan)
  expect(readPlan('{')).toEqual(emptyPlan)
  expect(readPlan('{"arenas":5,"changes":null}')).toEqual({ mode: '', arenas: null, preset: null, changes: {} })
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
  expect(difficultyOf({ ...emptyPlan, preset: 'normal' }, [normal], ratings, 'hold')).toBe(normal)
})

test('the graph fills its box, and small changes look small', () => {
  expect(graph([1000, 1200], 100, 50, 5)).toEqual([{ x: 5, y: 45 }, { x: 95, y: 5 }])
  expect(graph([1000, 1010], 100, 50, 5)).toEqual([{ x: 5, y: 27 }, { x: 95, y: 23 }])
  expect(graph([1000], 100, 50, 5)).toEqual([{ x: 5, y: 25 }])
})
