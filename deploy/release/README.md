# Zharfa — release bundle install (Windows laptop)

A release bundle `zharfa-<version>.zip` runs Zharfa from prebuilt images: no
source code, no build tools and no internet on the install. Built by
`deploy/release/build-release.sh <version>` (see `deploy/README.md`, "Release bundles").

Needs Docker Desktop (Linux containers) and Windows PowerShell 5.1 or PowerShell 7.

## Install folder

Everything lives in one folder, `C:\Zharfa` below:

| Path | What |
| --- | --- |
| `zharfa.ps1` | the helper; each successful update replaces it with the new version's copy |
| `config\.env` | settings and secrets (from `.env.example`); never part of a bundle |
| `config\mabna-config\` | purchasing source map + allowlist (default `ZHARFA_MABNA_CONFIG_DIR`) |
| `backups\` | database dumps (default `ZHARFA_BACKUP_DIR`) |
| `bundles\` | put new `zharfa-<version>.zip` files here |
| `releases\<version>\` | unpacked bundles; the current and the previous one are kept |
| `state\current-version.txt` | the installed version (`previous-version.txt`: the one before) |
| `state\update-status.json` | progress of the last update |
| `state\update.log` | update log |

Two Docker volumes sit outside this folder: `zharfa_zharfa-postgres` (the
database) and `zharfa_zharfa-secrets` (the cloud AI key saved in Settings → AI,
encrypted, plus the key ring that protects it and the sign-in sessions). Updates
and rollbacks keep both; a rollback restores the database only, so a key saved
from the UI stays as it is. The secrets volume is never part of a backup.

`ZHARFA_BACKUP_DIR` and `ZHARFA_MABNA_CONFIG_DIR` may be set in `config\.env`,
but only as absolute paths (each release lives in its own folder, so a relative
path would point somewhere new after every update). Inside `config\.env` the map
and allowlist paths stay container paths (`/etc/zharfa/mabna/...`).

## Updating

No file server is required. You upload `zharfa-<version>.zip` somewhere the
manager can open (Google Drive with "Anyone with the link", or any HTTPS
direct zip URL) and send her the link.

**In the app (after this helper is installed):** Settings → به‌روزرسانی برنامه.
She pastes the link and clicks دریافت و به‌روزرسانی. Windows asks to open the
Zharfa helper; she confirms. The helper downloads the zip, updates, and rolls
back by itself if the new version is not healthy.

**Without the in-app page (this helper only):** she downloads the zip to the
Desktop or Downloads, then double-clicks **Zharfa update**. The shortcut also
still looks in `C:\Zharfa\bundles\`.

`install-shortcut` registers the `zharfa:` protocol the Settings page uses.

The same from a prompt, with any bundle path:

```powershell
powershell -ExecutionPolicy Bypass -File C:\Zharfa\zharfa.ps1 update C:\path\to\zharfa-1.4.0.zip
```

`update` asks nothing. In order it:

1. **updating**: checks Docker is running, unpacks the bundle, checks the
   image checksum and that the version is newer than the installed one (an older
   bundle is refused: database changes only go forward; `-AllowDowngrade` overrides).
2. **backing-up**: stops the API and takes a `pre-update` database backup.
3. **loading**: loads the new images (`docker load`).
4. **starting**: starts the new version and waits until `/api/health` reports
   the new version (default up to 300 s, `-HealthTimeoutSeconds`).
5. **done**: records the version, keeps the previous release for rollback,
   removes older releases and their images.

A failure in steps 1–3 changes nothing: the API is started again and the old
version keeps running. A failure in step 4 rolls back by itself
(**rolling-back**): it stops the new version, replaces the database with the
`pre-update` backup (the database a new migration may have changed is kept as
`zharfa_replaced` until the next rollback), starts the previous release and
checks its health. The status ends as `failed` with `rolledBack: true`, or
`rolledBack: false` and a message saying what is left to do.

`state\update-status.json` (UTF-8 JSON, replaced whole at every step):

```json
{
  "state": "done",
  "fromVersion": "1.3.0",
  "toVersion": "1.4.0",
  "bundle": "C:\\Zharfa\\bundles\\zharfa-1.4.0.zip",
  "backup": "zharfa-20261210-091500-pre-update.dump",
  "rolledBack": false,
  "startedAt": "...",
  "updatedAt": "...",
  "message": "Version 1.4.0 is running.",
  "log": "C:\\Zharfa\\state\\update.log"
}
```

`state` is one of `updating`, `backing-up`, `loading`, `starting`,
`rolling-back`, `done`, `failed`. Exit codes: `0` done or nothing to do, `1`
failed, `2` usage or setup error, `3` another update is already running.

## Everyday commands

```powershell
C:\Zharfa\zharfa.ps1 status      # installed and running version, last update, containers
C:\Zharfa\zharfa.ps1 up          # start;  down = stop (data kept);  restart
C:\Zharfa\zharfa.ps1 logs        # follow API logs (Ctrl+C)
C:\Zharfa\zharfa.ps1 backup      # back up now;  backups = list backups
C:\Zharfa\zharfa.ps1 restore zharfa-20261210-091500-manual.dump   # asks first
```

`restore` takes a `pre-restore` backup first, then replaces the whole database
with the chosen backup.

## First install on a new machine

1. Install Docker Desktop. Make sure `postgres:18-alpine` is available: either
   build the bundle with `--include-postgres` or `docker pull postgres:18-alpine`
   once while online.
2. Create `C:\Zharfa\config`, copy `.env.example` from the bundle to
   `C:\Zharfa\config\.env` and fill it in (`ZHARFA_DATA_MODE=production`,
   `POSTGRES_PASSWORD`, the bootstrap Admin, `Sync__NightlyEnabled=false`, ...).
   Put the source map and allowlist in `C:\Zharfa\config\mabna-config\`.
3. Copy `zharfa.ps1` from the bundle to `C:\Zharfa\zharfa.ps1`, then run
   `zharfa.ps1 update <bundle.zip>` and `zharfa.ps1 install-shortcut`.

With no installed version and no `zharfa_zharfa-postgres` volume, `update`
treats it as a new install: it skips the backup (there is no data yet), and if
the new install does not become healthy it stops it and reports `failed`.

## Moving an install from a source checkout (git clone) to bundles

Attended, one time. The database stays in the Docker volume
`zharfa_zharfa-postgres`: the bundle uses the same compose project name
(`zharfa`), so nothing is copied.

1. In the checkout: `.\deploy\zharfa.ps1 backup`. Keep the checkout until the end.
2. Create `C:\Zharfa\config` and copy `deploy\.env` to `C:\Zharfa\config\.env`
   and `deploy\mabna-config\*` to `C:\Zharfa\config\mabna-config\`.
3. In `config\.env`, set `ZHARFA_BACKUP_DIR` to the **absolute** path of the
   folder the checkout writes backups to now (by default
   `<checkout>\deploy\backups`; if `.env` already has an absolute value, keep it).
   The update stops if the running install's backup lands anywhere else. Moving
   the backups to `C:\Zharfa\backups` can be done after the first update: copy
   the dumps there and remove the line.
4. Copy `zharfa.ps1` from the bundle to `C:\Zharfa\zharfa.ps1` and run
   `zharfa.ps1 update <bundle.zip>` while the checkout's stack is running.
5. Check: `zharfa.ps1 status` shows the new version, sign in, the data and the
   last sync time are there. Run `zharfa.ps1 install-shortcut`.
6. When all is well, delete the checkout (or keep it a while; it no longer runs anything).

There is no earlier release to go back to on this first update: if it fails
after starting, the database is restored from the `pre-update` backup and the
checkout's stack is started again by hand with `.\deploy\zharfa.ps1 up` in the checkout.
