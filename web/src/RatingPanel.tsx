import { useState, type PointerEvent } from 'react'
import type { Rating, Values } from './api'
import { graph } from './plan'

const width = 380, height = 72

const level = (s: Values) => s.reactionMs && s.aimErrorDeg
  ? `At this level, bots shoot about ${s.reactionMs} ms after they first see you, and aim up to ${s.aimErrorDeg} degrees off.` : ''

/** The rating of one mode with a graph of the last reps. */
export function RatingPanel({ mode, rating, blocked, onFair }: { mode: string; rating: Rating; blocked: string[]; onFair(): void }) {
  const [at, setAt] = useState<number>()
  const { history } = rating
  const points = graph(history, width, height)
  const last = points.length - 1
  // The history can get longer or change while the pointer is on it.
  const shown = at !== undefined && at <= last ? at : undefined
  const firstRep = rating.reps - last

  const point = (e: PointerEvent<SVGSVGElement>) => {
    const box = e.currentTarget.getBoundingClientRect()
    setAt(Math.max(0, Math.min(last, Math.round((e.clientX - box.left) / box.width * last))))
  }

  return (
    <div className="rating">
      <div className="row">
        <strong>{Math.round(shown === undefined ? rating.value : history[shown]!)}</strong>
        <small>
          {shown !== undefined ? (firstRep + shown === 0 ? 'at the start' : `after rep ${firstRep + shown}`)
            : rating.reps === 0 ? `Start value for ${mode}` : `${mode}, ${rating.reps} rated ${rating.reps === 1 ? 'rep' : 'reps'}`}
        </small>
      </div>
      {last > 0 && (
        <svg viewBox={`0 0 ${width} ${height}`} role="img" onPointerMove={point} onPointerLeave={() => setAt(undefined)}
          aria-label={`${mode} rating over the last ${last} rated reps: from ${Math.round(history[0]!)} to ${Math.round(rating.value)}, lowest ${Math.round(Math.min(...history))}, highest ${Math.round(Math.max(...history))}`}>
          {shown !== undefined && <path className="cross" d={`M${points[shown]!.x} 0V${height}`} />}
          <polyline points={points.map(p => `${p.x},${p.y}`).join(' ')} />
          <circle cx={points[shown ?? last]!.x} cy={points[shown ?? last]!.y} r="4.5" />
        </svg>
      )}
      {/* Only the chat can do this. The page has no settings here. */}
      {blocked.length > 0 && <p className="warn">Reps do not count now, because you changed in the chat: {blocked.join(', ')}. <button className="link" onClick={onFair}>Undo this</button></p>}
      <p className="quiet">{level(rating.settings)}</p>
      <p className="quiet">
        {rating.reps < 20 ? 'Win a rep and the bots get harder, lose and they get easier. The first 20 reps find your level quickly.'
          : 'Win a rep and the bots get harder, lose and they get easier, so that you win about 6 of 10.'}
      </p>
    </div>
  )
}
