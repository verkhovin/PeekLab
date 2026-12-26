// Installs the exact versions from web/package-lock.json. Does nothing when they are already there.
import { spawnSync } from 'node:child_process'
import { statSync } from 'node:fs'
import { fileURLToPath } from 'node:url'

const web = fileURLToPath(new URL('../web/', import.meta.url))
const changed = file => statSync(web + file, { throwIfNoEntry: false })?.mtimeMs ?? 0

if (changed('node_modules/.package-lock.json') < changed('package-lock.json')) {
  // npm is a script on Windows, so it needs a shell.
  const npm = spawnSync('npm ci --ignore-scripts --no-fund --no-audit', { cwd: web, stdio: 'inherit', shell: true })
  if (npm.status !== 0) {
    console.error('npm could not install the packages of the web page')
    process.exit(1)
  }
}
