# Release checklist

What is missing for the first public release (Web is the main target). Work goes step by step; tick items as they land.

## Decisions (user, 2026-10-02)

- Name: **Chanchess** everywhere (README/PLAN still say "Pawn Storm"; code names `PawnStorm.*` stay).
- `companyName`: **Puff Luv**.
- Remove unused packages (done): `ai.inference`, `ai.assistant`, `2d.aseprite`, `2d.psdimporter`, `2d.spriteshape`,
  `2d.tilemap` + `tilemap.extras`, `timeline`.
- Hosting: own VPS (nginx, HTTPS). Brotli, served with `Content-Encoding: br`; no decompression fallback.

## 1. Build

- [x] **Web - Release** build profile: Development off, Brotli compression, file names as hashes,
      managed stripping Medium, exceptions "explicitly thrown only", code optimization Disk Size LTO.
      The Development profile stays for testing.
- [x] Release build size: 12 MB (`wasm.br` 7.3 MB, `data.br` 4.6 MB); the Development build is 88 MB.
- [ ] Release build smoke-tested in a browser (`python tools/web/serve.py`), esp. online play after stripping.
- [x] Unity splash screen off.

## 2. Identity

- [x] One name everywhere: `productName`, README, PLAN, in-game title.
- [x] `companyName` set.
- [x] Version in `major.minor.patch` form: `1.0.0` (the merge to `main` bumps it).
- [x] App icon: the cburnett knight on the panel color, `Art/Icon/AppIcon.png` (made from `wN.png`).
- [x] Custom WebGL template `Assets/WebGLTemplates/Chanchess`: full-window canvas, own title, favicon, loading
      screen, no Unity branding. Used by both Web profiles.
- [x] **Bug:** settings and game history were not persisted on Web (files in `persistentDataPath` never reached
      IndexedDB). The template sets `autoSyncPersistentDataPath: true`. Check: change a setting, reload, it stays.

## 3. Legal

- [ ] In-game "About" screen: version, piece art credit (cburnett, CC BY-SA 3.0), fonts (Noto, SIL OFL),
      Unity Services notice, link to the privacy policy.
- [ ] Privacy policy (anonymous Unity Authentication ID, Relay/Sessions for online play, local settings only).

## 4. Cleanup

- [x] `Assets/Scenes/SampleScene.unity` (template) deleted and dropped from Build Settings.
- [ ] Delete `Assets/_Recovery/` (crash autosave, identical to `Main.unity`; untracked): by hand.
- [x] README: online mode, release build steps; deploy guide in [DEPLOY.md](DEPLOY.md).

## 5. Verification

- [ ] Manual smoke test on the release build: Chrome, Firefox, Safari/iOS, Android browser; portrait;
      online game with network loss, background tab, host migration.
- [ ] Unity Services: Relay/Sessions quotas checked, usage alerts on; the game shows a clear message when services are down.
- [ ] (Optional) PlayMode smoke test: app starts, main menu opens, a game vs AI plays a few moves.

## 6. Ship

- [ ] Merge `online-multiplayer` and release work into `main`, bump the version (rule 9).
- [ ] Tag the release.
