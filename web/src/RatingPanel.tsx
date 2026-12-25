import { useState, type PointerEvent } from 'react'
import type { Rating } from './api'
import { graph } from './plan'

const width = 380, height = 72

/** The rating of one mode with a graph of the last reps. */
export function RatingPanel({ mode, rating, blocked }: { mode: string; rating: Rating; blocked: string[] }) {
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
      <p className={blocked.length > 0 ? 'warn' : 'quiet'}>
        {blocked.length > 0 ? `Reps do not count now, because you changed: ${blocked.join(', ')}.`
          : rating.reps < 20 ? 'The bots adapt to you. The first 20 reps find your level quickly.'
          : 'The bots adapt, so that you win about 6 of 10 reps.'}
      </p>
    </div>
  )
}
