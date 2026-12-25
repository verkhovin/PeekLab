# Test plan for milestone 0

Takes about 20 minutes, without the HUD part. Write results in the table at the end of `findings.md`.

## 1. Set up the server

1. Close CS2.
2. Create the server. This reads your installed game but does not change it. It needs about 3 GB:

   ```powershell
   powershell -ExecutionPolicy Bypass -File scripts\setup-spike-server.ps1 -LinkFrom "C:\Program Files (x86)\Steam\steamapps\common\Counter-Strike Global Offensive"
   ```

   If the linked server does not start, delete `PeekLab-server` in your home folder and run the script without `-LinkFrom`. That downloads about 70 GB. Deleting the linked folder does not delete the installed game.
3. Start it:

   ```powershell
   powershell -ExecutionPolicy Bypass -File scripts\start-spike-server.ps1
   ```

4. In the server window, type `meta list`, then `css_plugins list`, then `bc_status`.
   **Expect:** CounterStrikeSharp, BotController and MultiAddonManager in the first list, both PeekLab spikes and BotControllerImpl in the second, and no "failed" in the third. If Metamod is missing, look for `metamod-fatal.log` in the server folder and stop here.
5. In another window, run `netstat -an | findstr 27015`. **Expect:** only `127.0.0.1:27015`, not `0.0.0.0:27015`.
6. Open CS2 and type `connect 127.0.0.1:27015` in the console. Join a team.

## 2. Swing

1. Stand behind a corner, about 80 units from its edge. Look the way the bot should face.
2. Type `!sp_bot` in chat and walk away. **Expect:** a bot at that place, standing still.
3. Go to where you would hold the angle. Type `!sp_swing left` or `!sp_swing right`.
   **Expect:** the bot strafes out and stops sharply. Chat shows distance, peak speed and braking.
4. Type `!sp_back`. **Expect:** it strafes back to its spot.
5. Repeat five times, also with a distance: `!sp_swing left 140`. **Judge:** does it look like a player?

## 3. Aim and shoot

1. With the bot in view, type `!sp_aim` and walk around. **Expect:** smooth tracking with no snapping. Type it again to stop.
2. Type `!sp_shoot`. **Expect:** one bullet at your head, "bullets fired: 1", and an impact less than 1 degree from the aim angle.
3. Type `!sp_back`, then `!sp_fight left`. **Expect:** it swings, stops, waits about 450 ms after seeing you, then shoots.
4. Repeat, but hide before it shoots. **Expect:** "lost sight, shot cancelled".

## 4. Line of sight

1. Type `!sp_los`. Text in the middle of the screen shows what each side can see.
2. Test: full view, only the head showing, only a shoulder showing, a thin gap, through glass, and fully hidden.
   **Expect:** YES only for parts you can really see. Note every mismatch.
3. Type `!sp_stop`. **Expect:** the bot acts like a normal bot again.

## 5. Clickable panel

Needs your Steam account, because the layout must be in a Workshop addon.

1. In CS2 settings, search for "Install Counter-Strike Workshop Tools", confirm, and restart the game.
2. In the Workshop Tools, create an addon named `peeklab_spike`.
3. Copy `spikes/HudSpike/addon/layout` to `panorama/layout/custom_game` in the addon's content folder, and `styles` to `panorama/styles/custom_game`.
4. Compile both files and publish the addon as **unlisted**. Note its Workshop ID.
5. Start the server with `scripts\start-spike-server.ps1 -ClientAddon <ID>` and connect.
6. Type `!sp_hud`. **Expect:** a panel and a mouse cursor.
7. Press "Click me" several times. **Expect:** the count and the bar change each time.
8. Press "Close". **Expect:** the panel and the cursor disappear.

## Done when

You have seen the bot swing and shoot, and it looks believable to you. If it does not, stop and discuss options before milestone 1.
