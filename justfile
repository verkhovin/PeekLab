# Commands for working on PeekLab. `just` lists them. Players do not need this file.

# Plain commands only, so that every recipe works in both shells.
set windows-shell := ["powershell.exe", "-NoLogo", "-NoProfile", "-ExecutionPolicy", "Bypass", "-Command"]

# The .NET SDK is often installed here without being on the PATH.
export PATH := home_directory() / ".dotnet" + PATH_VAR_SEP + env("PATH")

[private]
default:
    @just --list --unsorted

# Panel and web page, both reload when you edit
dev *options:
    node scripts/dev.mjs {{ options }}

# Unit tests of the C# code and the web page
test: test-cs test-web

# Only the C# tests, for example: just test-cs --filter RatingTests
test-cs *options:
    dotnet test tests/PeekLab.Tests --nologo {{ options }}

# Only the tests of the web page
test-web:
    node scripts/web-packages.mjs
    npm --prefix web test --silent

# Release build of everything, with all tests
[windows]
build:
    & scripts/build.ps1

# Release build of everything, with all tests
[unix]
build:
    bash scripts/build.sh

# Create the CS2 server from your installed game, or update it after a CS2 update
[windows]
setup *options:
    & scripts/setup-server.ps1 {{ options }}

# Build and copy to the CS2 server
[windows]
deploy:
    & scripts/deploy.ps1

# Start the built panel, like PeekLab.cmd
[windows]
up:
    & scripts/start-panel.ps1

# Try this checkout next to others: its own server, data and ports. For example: just apart -NoBuild
[windows]
apart *options:
    & scripts/apart.ps1 {{ options }}

# Compile the panel that players see in the game, before publishing it. Needs the CS2 Workshop Tools
[windows]
hud *options:
    & scripts/hud.ps1 {{ options }}

# Make the zip for players, for example: just package 0.1.0
[windows]
package version:
    & scripts/package.ps1 -Version {{ version }}

# Let GitHub build a new version and make a draft of the release, for example: just release 0.1.0
[windows]
release version *options:
    & scripts/release.ps1 -Version {{ version }} {{ options }}

# Play reps on the server without a person, for example: just selftest hold 50
[windows]
selftest mode="repeek" reps="50":
    & scripts/start-server.ps1 -SelfTest {{ reps }} -Mode {{ mode }}

# Check that every bot spot of a mode comes into view
[windows]
check-arenas mode="repeek":
    & scripts/start-server.ps1 -CheckArenas -Mode {{ mode }}

# Check that practice goes on after the player leaves and comes back, and after a new round or warmup
[windows]
check-rejoin mode="repeek":
    & scripts/start-server.ps1 -CheckRejoin -Mode {{ mode }}

# Check that another mode can start during practice, and that practice starts when the game lets no bots in
[windows]
check-switch:
    & scripts/start-server.ps1 -CheckSwitch
