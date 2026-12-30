// Runs the panel and the web page for development. Both reload when their code changes.
// Options go to the panel, for example: node scripts/dev.mjs --DataDir /tmp/peeklab-data
import { spawn } from 'node:child_process'
import { existsSync, readFileSync, writeSync } from 'node:fs'
import { createRequire } from 'node:module'
import { homedir } from 'node:os'
import { join } from 'node:path'
import { fileURLToPath, pathToFileURL } from 'node:url'
import './web-packages.mjs'

const root = fileURLToPath(new URL('..', import.meta.url))
const web = join(root, 'web')
const args = process.argv.slice(2)
// The panel wants a value after each option.
const editBuiltIn = args.findIndex(a => a.toLowerCase() === '--editbuiltin')
if (editBuiltIn >= 0 && !/^(true|false)$/i.test(args[editBuiltIn + 1] ?? '')) args.splice(editBuiltIn + 1, 0, 'true')
const option = (name, normal) => {
  const at = args.findIndex(a => a.toLowerCase() === `--${name.toLowerCase()}`)
  return at < 0 ? normal : args[at + 1]
}
const backend = `http://127.0.0.1:${option('Port', '27420')}`
// The panel moves the folder of older versions at its start. When it cannot, it uses that one.
const dataDir = () => option('DataDir', [join(homedir(), '.peeklab', 'data'), join(homedir(), 'PeekLab-data')].find(existsSync))
const wait = ms => new Promise(done => setTimeout(done, ms))
const answers = () => fetch(`${backend}/ping`, { signal: AbortSignal.timeout(2000) }).then(a => a.ok, () => false)

if (await answers()) {
  console.error('PeekLab is already running. Close its window first.')
  process.exit(1)
}

process.env.PEEKLAB_BACKEND = backend
const { createServer } = await import(pathToFileURL(createRequire(join(web, 'package.json')).resolve('vite')))
const page = await createServer({ root: web })
try { await page.listen() }
catch (e) {
  console.error(`The page did not start: ${e.message}. Is another \`just dev\` running?`)
  process.exit(1)
}

const panel = spawn('dotnet', ['watch', '--non-interactive', '--project', join(root, 'src', 'PeekLab.Panel'), 'run', '--',
  '--ContentDir', join(root, 'content'), '--OpenBrowser', 'false', ...args], { stdio: 'inherit' })
panel.on('error', e => { console.error(`dotnet did not start: ${e.message}`); process.exit(1) })
panel.on('exit', (code, signal) => {
  // Written directly, because process.exit can lose console output that goes to a pipe.
  writeSync(2, `${new Date().toLocaleString('sv')} dotnet watch ended: exit code ${code ?? 'none'}, signal ${signal ?? 'none'}\n`)
  process.exit(code ?? 1)
})
// Ctrl+C reaches the panel too, which then stops the CS2 server. `dotnet watch` can stay behind and wait for an edit, so we end it.
const stop = async () => {
  while (await answers()) await wait(300)
  await wait(1000)
  panel.kill('SIGTERM')
}
process.once('SIGINT', stop)
process.on('SIGINT', () => {})
process.on('SIGTERM', () => panel.kill('SIGTERM'))

while (!await answers()) await wait(300)
// Sets the cookie that the panel asks for, then goes to the page.
const login = `/open?key=${JSON.parse(readFileSync(join(dataDir(), 'secrets.json'), 'utf8')).PageKey}`
console.log(`\n  Development page: ${page.resolvedUrls.local[0]}\n  First time in a browser: ${new URL(login, page.resolvedUrls.local[0])}\n`)
if (option('OpenBrowser', 'true') !== 'false') {
  page.config.server.open = login
  page.openBrowser()
}
