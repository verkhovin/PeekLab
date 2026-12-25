# Web API of the control panel

The page in `web/` uses only this. It is not stable yet.

- Address: `http://127.0.0.1:27420`. Bodies are JSON with `Content-Type: application/json`.
- Every request needs the `peeklab` cookie, which `/open?key=<secret>` sets. The secret is made at the first start and kept in `PeekLab-data/secrets.json`.
- `Host` must be this address. Requests that change something also need this address as `Origin`.
- `200` means it worked. `409` comes with `{ "problem": "a sentence for the user" }`. Other codes mean that the request itself is wrong.

| Request | Body | Action |
|---|---|---|
| `GET /api/live` | | Server-sent events: `state` (everything about the server, the session and the ratings, at every change), `rep` (a finished rep), `library` (load the library again) |
| `GET /api/settings`, `GET /api/weapons` | | Names, labels and limits of all settings |
| `POST /api/servers/local/start` | `{ map }` | Start the CS2 server |
| `POST /api/servers/local/stop` | | Stop it |
| `POST /api/servers/local/practice/start` | `{ mode, arenas: [{ set, arena }], preset, settings }` | Start a session. Without `arena`, the whole set |
| `POST .../practice/stop`, `next`, `prev`, `restart` | | The same as the chat commands |
| `POST .../practice/repeat` | `{ times }` | 0 is endless |
| `POST .../practice/set` | `{ name, value }` | Change a setting. The value is text |
| `POST .../practice/reset` | `{ name }` | Undo a change. `null` undoes all |
| `POST .../practice/preset` | `{ id }` | Use a preset, `rating` for the player's rating, or `null` for none |
| `GET /api/library` | | Arena sets, presets, and files with errors |
| `POST /api/library/check` | `{ file, text }` | What is inside a pack. Changes nothing |
| `POST /api/library/import` | `{ file, text, choices: [{ kind, id, action }] }` | Actions: `add`, `replace`, `keepBoth`, `skip` |
| `POST /api/library/export` | `{ items: [{ kind, id }], name, author }` | Returns the pack |
| `POST /api/library/copy`, `delete` | `{ kind, id }` | `kind` is `arenaSet` or `preset` |

## The live link

The plugin connects to `/link` with a web socket. The messages are in `src/PeekLab.Domain/Link.cs`. The backend gives the address and a secret to the server that it starts, in environment variables. The secret is new for each start. If the backend is gone for 15 seconds, the server stops by itself.
