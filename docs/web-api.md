# Web API of the control panel

The page in `web/` uses only this. It is not stable yet.

- Address: `http://127.0.0.1:27420`. Bodies are JSON with `Content-Type: application/json`.
- Every request needs the `peeklab` cookie, which `/open?key=<secret>` sets. The secret is made at the first start and kept in `.peeklab/data/secrets.json` in the user folder.
- `Host` must be this address. Requests that change something also need this address as `Origin`.
- `200` means it worked. `409` comes with `{ "problem": "a sentence for the user" }`. Other codes mean that the request itself is wrong.

| Request | Body | Action |
|---|---|---|
| `GET /api/live` | | Server-sent events: `state` (everything about the server, the session, the ratings, and the last 20 results of each arena, at every change. `version` tells the page when to load itself again), `rep` (a finished rep), `library` (load the library again) |
| `GET /api/settings`, `GET /api/weapons` | | Names, labels and limits of all settings |
| `POST /api/servers/local/start` | `{ map }` | Start the CS2 server. When CS2 was updated, the setup runs first |
| `POST /api/servers/local/repair` | | Set up the CS2 server again. While that runs, needs the CS2 folder or has failed, `setup` in the state says so |
| `POST /api/servers/local/find-game` | | Open a folder window on this PC, when CS2 was not found. Answers when the window is closed |
| `POST /api/update/skip` | | Stop the download of a new version, and go on with this one until the next start. Until then, `setup` in the state has the status `updating` |
| `POST /api/quit` | | End PeekLab and the CS2 server. The release also ends by itself after some minutes without an open `/api/live` and without a player |
| `POST /api/servers/local/map` | `{ map }` | Change the map of the running server. Ends the session. Until the map has loaded, `server.nextMap` in the state has its name |
| `POST /api/servers/local/stop` | | Stop it |
| `POST /api/servers/local/practice/start` | `{ mode, arenas: [{ set, arena }], preset, settings }` | Start a session. Without `arena`, the whole set |
| `POST .../practice/stop`, `next`, `prev`, `restart` | | The same as the chat commands |
| `POST .../practice/repeat` | `{ times }` | 0 is endless |
| `POST .../practice/set` | `{ name, value }` | Change a setting. The value is text |
| `POST .../practice/reset` | `{ name }` | Undo a change. `null` undoes all |
| `POST .../practice/preset` | `{ id }` | Use a preset, `rating` for the player's rating, or `null` for none. Undoes changes to what the preset sets |
| `GET /api/library` | | Arena sets with the places for the previews, presets, drafts of the editor, and files with errors |
| `POST /api/library/check` | `{ file, text }` | What is inside a pack. Changes nothing |
| `POST /api/library/import` | `{ file, text, choices: [{ kind, id, action }] }` | Actions: `add`, `replace`, `keepBoth`, `skip` |
| `POST /api/library/export` | `{ items: [{ kind, id }], name, author }` | Returns the pack |
| `POST /api/library/copy`, `delete` | `{ kind, id }` | `kind` is `arenaSet` or `preset` |
| `GET /api/modes` | | The modes that come with PeekLab. Works without a server |
| `GET /api/maps/<map>` | | Position and size of the map pictures, the floors, and the walkable surface |
| `GET /api/maps/<map>/floors/<number>` | | The picture of a floor as PNG, read from the user's own CS2 files |
| `POST /api/editor/new` | `{ map, mode, name, author }` | An empty arena set with a free ID. Nothing is stored yet |
| `POST /api/editor/open` | `{ id }` | The draft or the arena set. Built-in sets open as a copy, unless `canEdit` is true in the library. Returns `{ json, isDraft, copyOf, issues }` |
| `POST /api/editor/keep` | `{ text }` | Store the set as a draft, also when it has problems. Returns `{ issues }` |
| `POST /api/editor/save` | `{ text }` | Put it in the library and remove the draft. Refused when it has errors |
| `POST /api/editor/discard` | `{ id }` | Delete the draft |

Fields that the page does not know must be sent back unchanged. Drafts are in `.peeklab/data/drafts`.

## The live link

The plugin connects to `/link` with a web socket. The messages are in `src/PeekLab.Domain/Link.cs`. The backend gives the address and a secret to the server that it starts, in environment variables. The secret is new for each start. If the backend is gone for 15 seconds, the server stops by itself.
