#!/usr/bin/env bash
# Builds PeekLab and runs the unit tests, like build.ps1 on Windows. Needs the .NET 10 SDK, Node 22 or newer, curl and unzip.
set -euo pipefail
cd "$(dirname "$0")/.."
export PATH="$HOME/.dotnet:$PATH"

# The one package that the build needs. It is the same file on every system.
read -r url hash < <(node -p 'const p = JSON.parse(fs.readFileSync("versions.json", "utf8")).packages.find(p => p.name === "BotController (CSS API)"); `${p.url} ${p.sha256}`')
zip=".cache/$(basename "$url")"
mkdir -p .cache lib
[ -f "$zip" ] || curl -fsSL "$url" -o "$zip"
found=$(node -p 'crypto.createHash("sha256").update(fs.readFileSync(process.argv[1])).digest("hex")' "$zip")
if [ "$found" != "$hash" ]; then
    rm "$zip"
    echo "BotController: hash is $found, expected $hash. The download was removed." >&2
    exit 1
fi
unzip -ojq "$zip" '*BotControllerApi.dll' -d lib

for name in PeekLab.Core PeekLab.Modes.Repeek PeekLab.Modes.Hold PeekLab.Modes.Clear PeekLab.Panel; do
    dotnet build "src/$name" -c Release -v quiet --nologo
done
dotnet test tests/PeekLab.Tests --nologo

node scripts/web-packages.mjs
npm --prefix web test --silent
npm --prefix web run build --silent
