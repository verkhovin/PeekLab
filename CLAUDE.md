# For agents that work on PeekLab

Read [CONTRIBUTING.md](CONTRIBUTING.md) first: commands, folders and the rules for the code.

## Tests in the game

Several sessions often work at the same time, and somebody may be playing. So:

- Start a test server only with `just apart`, from the worktree of your change. It has its own server folder, data and ports. How it works: [Try several versions at the same time](CONTRIBUTING.md#try-several-versions-at-the-same-time).
- Never use `just up`, `just deploy`, `just selftest`, ports 27015 and 27420, `PeekLab-server` or `PeekLab-data` for a test, unless the user asks for it.
- Never stop, change or reuse the server of another session. Stop only what you started.
- When it is ready, give the user the address of the page and the line for the CS2 console, for example `connect 127.0.0.1:27040`, and say which change runs there.
