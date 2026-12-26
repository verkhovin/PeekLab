import type { ReactNode } from 'react'
import type { Mode, Ratings } from './api'
import { mapName, ratingOf } from './plan'

interface Props {
  modes: Mode[]
  map: string
  /** The mode of the session. */
  running?: string
  ratings?: Ratings
  /** What Start would use in this mode. */
  summary(mode: Mode): { arenas: number; difficulty: string; hasArenas: boolean }
  /** What is missing before a rep can start. Start takes care of it, unless it is blocked. */
  hint: string | null
  blocked: boolean
  /** The mode that starts by itself when nothing is missing, and what the player sees until then. */
  waiting?: string
  step: ReactNode
  onStart(mode: Mode): void
  onOpen(mode: Mode): void
  onMake(mode: Mode): void
}

/** What the modes are about. A mode from a mod has only its own description. */
const about: Record<string, { bots: string; win: string }> = {
  clear: {
    bots: 'Most of them hold an angle. Some swing at you when you come close. Not every spot has a bot, so check them all.',
    win: 'every bot is dead and you are at the end of the route.',
  },
  hold: {
    bots: 'They start hidden and swing at random times. A bot that survives its swing hides, and can come back.',
    win: 'every bot is dead. Stay close to your position, or the rep starts again.',
  },
  repeek: {
    bots: 'One bot waits, and you do not know where. Peek as often as you like, but it reacts faster after it has seen you once.',
    win: 'the bot is dead.',
  },
}

/** The first page of Practice: what each mode is, and a button to play it. */
export function ModePicker({ modes, map, running, ratings, summary, hint, blocked, waiting, step, onStart, onOpen, onMake }: Props) {
  return (
    <div className="picker">
      <div className="intro">
        <h1>What do you want to practise?</h1>
        <p className={blocked ? 'warn' : 'quiet'}>{hint ?? `You are on ${mapName(map)}. Each rep waits until you move.`}</p>
      </div>
      <ul className="modes">
        {modes.map(m => {
          const { arenas, difficulty, hasArenas } = summary(m)
          return (
            <li key={m.id} className={running === m.id || waiting === m.id ? 'mode running' : 'mode'}>
              <Glyph mode={m.id} />
              <h2>{m.name}</h2>
              <p>{m.description}</p>
              {about[m.id] && (
                <dl>
                  <dt>The bots</dt><dd>{about[m.id]!.bots}</dd>
                  <dt>You win when</dt><dd>{about[m.id]!.win}</dd>
                </dl>
              )}
              <div className="begin">
                <small>
                  {ratings && <span>Your rating: {Math.round(ratingOf(ratings, m.id).value)}</span>}
                  {map !== '' && <span>{!hasArenas ? `No arenas for ${mapName(map)} yet` : arenas === 0 ? 'No arenas chosen' : `${arenas} ${arenas === 1 ? 'arena' : 'arenas'}, ${difficulty}`}</span>}
                </small>
                {running === m.id
                  ? <button className="main big" onClick={() => onOpen(m)}>Running, open dashboard</button>
                  : waiting === m.id ? step
                  : <>
                      {map !== '' && arenas === 0
                        ? <button className="big" onClick={() => hasArenas ? onOpen(m) : onMake(m)}>{hasArenas ? 'Choose arenas' : 'Make arenas'}</button>
                        : <button className="main big" disabled={blocked} onClick={() => onStart(m)}>{running ? `Switch to ${m.name}` : `Start ${m.name}`}</button>}
                      {arenas > 0 && <button className="link" onClick={() => onOpen(m)}>Set up first</button>}
                    </>}
              </div>
            </li>
          )
        })}
      </ul>
    </div>
  )
}

/** Takes the place of the Start button until the player is on the server. */
export function NextStep({ text, join, onCancel }: { text: string; join?: string; onCancel(): void }) {
  return (
    <div className="step">
      <p role="status">{text}</p>
      {join && <a className="button main big" href={`steam://connect/${join}`}>Join</a>}
      <button className="link" onClick={onCancel}>Cancel</button>
    </div>
  )
}

/** The situation of a mode seen from above: walls grey, you amber, bots red. Unknown modes get only a wall. */
function Glyph({ mode }: { mode: string }) {
  return (
    <svg viewBox="0 0 96 48" aria-hidden="true">
      {mode === 'repeek' && <>
        <path className="wall" d="M34 4h10v26H34z" /><path className="sight" d="M22 38 82 14" />
        <circle className="you" cx="22" cy="38" r="5" /><circle className="you ghost" cx="22" cy="18" r="5" /><path className="move" d="M22 26v5" /><circle className="bot" cx="82" cy="14" r="5" />
      </>}
      {mode === 'hold' && <>
        <path className="wall" d="M58 4h8v13h-8zM58 31h8v13h-8z" /><path className="sight" d="M18 24h64" />
        <circle className="you" cx="18" cy="24" r="5" /><circle className="bot" cx="80" cy="24" r="5" /><circle className="bot ghost" cx="80" cy="8" r="5" /><circle className="bot ghost" cx="80" cy="40" r="5" />
      </>}
      {mode === 'clear' && <>
        <path className="wall" d="M30 4h8v18h-8zM56 26h8v18h-8z" /><path className="route" d="M12 40h34V10h36" />
        <circle className="you" cx="12" cy="40" r="5" /><circle className="bot" cx="22" cy="10" r="5" /><circle className="bot" cx="74" cy="36" r="5" /><circle className="bot ghost" cx="88" cy="22" r="5" />
      </>}
      {!['repeek', 'hold', 'clear'].includes(mode) && <path className="wall" d="M43 8h10v32H43z" />}
    </svg>
  )
}
