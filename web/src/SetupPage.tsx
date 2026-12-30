import { api, type Setup } from './api'
import type { Act } from './App'

/** In place of everything else, because nothing works without the practice server. */
export function SetupPage({ setup, act }: { setup: Setup; act: Act }) {
  return (
    <main className="setup">
      <h1>{setup.title}</h1>
      {setup.status === 'running' && (
        <>
          <progress max={100} value={setup.percent} aria-label="Progress" />
          <p className="row"><span>{setup.step ?? 'Starting'}</span><span className="score">{setup.percent}%</span></p>
          <p className="quiet">PeekLab makes a practice server next to your CS2. Your game is not changed, and it can stay open. Your arenas and ratings stay.</p>
        </>
      )}
      {(setup.status === 'updating' || setup.status === 'restarting') && (
        <>
          <progress max={100} value={setup.percent} aria-label="Progress" />
          <p className="row"><span>{setup.step ?? 'Starting'}</span><span className="score">{setup.percent}%</span></p>
          {setup.status === 'updating' ? (
            <>
              <p className="quiet">PeekLab starts again by itself when it is ready. Your arenas and ratings stay.</p>
              <button onClick={() => act(() => api.skipUpdate())}>Not now</button>
            </>
          ) : <p className="quiet">This page comes back by itself in a moment. If it does not, start PeekLab.exe again.</p>}
        </>
      )}
      {setup.status === 'needsGame' && (
        <>
          <p>PeekLab did not find CS2 on this PC. Show it the folder. To find it in Steam, right-click CS2, then choose Manage and Browse local files.</p>
          <button className="main big" onClick={() => act(() => api.findGame())}>Choose the folder</button>
        </>
      )}
      {setup.status === 'failed' && (
        <>
          <p className="bad" role="alert">{setup.problem}</p>
          <button className="main big" onClick={() => act(() => api.repair())}>Try again</button>
        </>
      )}
    </main>
  )
}
