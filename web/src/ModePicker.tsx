import type { ReactNode } from 'react'
import type { Mode, Ratings } from './api'
import { mapName, ratingOf } from './plan'
import clear from './art/clear.webp'
import hold from './art/hold.webp'
import repeek from './art/repeek.webp'

interface Props {
  modes: Mode[]
  map: string
  /** The mode of the session. */
  running?: string
  ratings?: Ratings
  /** What Start would use in this mode. Without a difficulty, the rating sets it. */
  summary(mode: Mode): { arenas: number; difficulty?: string; hasArenas: boolean }
  /** What is missing before a rep can start. Start takes care of it, unless it is blocked. */
  hint: string | null
  blocked: boolean
  /** The mode that starts by itself when nothing is missing, and what the player sees until then. */
  waiting?: string
  step: ReactNode
  onStart(mode: Mode): void
  onOpen(mode: Mode): void
  onMake(mode: Mode): void
  guide: boolean
  onHideGuide(): void
  onEditor(): void
}

/** What the modes are about. A mode from a mod has only its own description. */
const about: Record<string, { bots: string; win: string }> = {
  clear: {
    bots: 'Most of them hold an angle. Some swing at you when you come close. Some are not always there, so check every spot.',
    win: 'Every bot is dead. You do not have to reach the end of the route.',
  },
  hold: {
    bots: 'They start hidden and swing at random times. A bot that survives its swing hides, and can come back.',
    win: 'Every bot is dead.',
  },
  repeek: {
    bots: 'One bot waits, and you do not know where. Peek as often as you like, but it reacts faster after it has seen you once.',
    win: 'The bot is dead.',
  },
}

/** Scenes on Mirage, whatever map is chosen. A mode from a mod has none. */
const pictures: Record<string, string> = { clear, hold, repeek }

/** The first page of Practice: what each mode is, and a button to play it. */
export function ModePicker({ modes, map, running, ratings, summary, hint, blocked, waiting, step, onStart, onOpen, onMake, guide, onHideGuide, onEditor }: Props) {
  return (
    <div className="picker">
      <div className="intro">
        <h1>What do you want to practise?</h1>
        <p className={blocked ? 'warn' : 'quiet'}>{hint ?? `You are on ${mapName(map)}. Each rep waits until you move.`}</p>
      </div>
      {guide && <Guide onHide={onHideGuide} />}
      <ul className="modes">
        {modes.map(m => {
          const { arenas, difficulty, hasArenas } = summary(m)
          const count = running === m.id ? 'running now' : map === '' ? '' : !hasArenas ? `no arenas for ${mapName(map)} yet` : arenas === 0 ? 'no arenas chosen'
            : `${arenas} ${arenas === 1 ? 'arena' : 'arenas'}${difficulty ? ` on ${difficulty}` : ''}`
          return (
            <li key={m.id} className={running === m.id || waiting === m.id ? 'mode running' : 'mode'}>
              <div className="shot">{pictures[m.id] && <img src={pictures[m.id]} alt="" width="960" height="600" />}</div>
              <div>
                <h2>{m.name}</h2>
                <p>{m.description}</p>
              </div>
              <div className="begin">
                {waiting === m.id ? step : <>
                  <div className="yours">
                    {ratings && <strong>{Math.round(ratingOf(ratings, m.id).value)}</strong>}
                    <small>{[ratings && 'Your rating', count].filter(Boolean).join(', ')}</small>
                  </div>
                  {running === m.id
                    ? <button className="main big" onClick={() => onOpen(m)}>Open dashboard</button>
                    : map !== '' && arenas === 0
                      ? <button className="big" onClick={() => hasArenas ? onOpen(m) : onMake(m)}>{hasArenas ? 'Choose arenas' : 'Make arenas'}</button>
                      : <button className="main big" disabled={blocked} onClick={() => onStart(m)}><Play />{running ? `Switch to ${m.name}` : `Start ${m.name}`}</button>}
                </>}
              </div>
              <div>
                {map !== '' && hasArenas && <button className="link setup-link" onClick={() => onOpen(m)}>Choose arenas and settings</button>}
                {about[m.id] && (
                  <dl>
                    <dt>The bots</dt><dd>{about[m.id]!.bots}</dd>
                    <dt>You win when</dt><dd>{about[m.id]!.win}</dd>
                  </dl>
                )}
              </div>
            </li>
          )
        })}
      </ul>
      <p className="quiet">Want to practise a spot that is not here? <button className="link" onClick={onEditor}>Make your own arena</button> on any map, or add one from a friend.</p>
    </div>
  )
}

/** For the first visit. The menu brings it back. */
function Guide({ onHide }: { onHide(): void }) {
  return (
    <section className="guide" aria-label="How it works">
      <div className="row"><h2>How it works</h2><button className="link" onClick={onHide}>Hide</button></div>
      <ol>
        <li><strong>Choose</strong><p>Pick a map at the top right and press Start below a mode. This also starts a practice server on your PC.</p></li>
        <li><strong>Join</strong><p>After about half a minute, press Join. CS2 opens and takes you to the server.</p></li>
        <li><strong>Play</strong><p>Each try is called a rep. It waits until you move, and ends when you win or die. Then the next one comes.</p></li>
        <li><strong>Improve</strong><p>Win and the bots get harder, lose and they get easier. Your rating shows your level in each mode.</p></li>
      </ol>
    </section>
  )
}

/** Takes the place of the Start button until the player is on the server. */
export function NextStep({ text, join, onCancel }: { text: string; join?: string; onCancel(): void }) {
  return (
    <div className="step">
      <p role="status">{text}</p>
      {join && <a className="button main big" href={`steam://connect/${join}`}>Join in CS2</a>}
      <button className="link" onClick={onCancel}>Cancel</button>
    </div>
  )
}

function Play() {
  return <svg className="play-sign" viewBox="0 0 9 10" aria-hidden="true"><path d="M0 0l9 5-9 5z" /></svg>
}
