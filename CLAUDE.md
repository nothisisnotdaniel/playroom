# PlayRoom — conventions

Every agent reads this file before working on PlayRoom. Keep it short and accurate.

- **What it is:** the control room for GameFactory. A small ASP.NET Core server on the user's Mac reads a
  GameFactory root (the folder that holds `factory/` and the game folders) and serves one web app (browser and
  home-screen PWA): jobs with their playtest results and screenshots, the backlogs with feel checks, one card per
  game, and each game's asset ledger. It is built on **RoomKit 0.9.0** (from `nothisisnotdaniel/roomkit`, restored from the local folder feed `~/Library/Application Support/RoomKit/feed`) the same way ControlRoom is: RoomKit gives the
  host, token gate, `Host` check, CSP, push, update check, backlogs, stories, search, capture, history and doctor;
  PlayRoom adds GameFactory's job format (`GameJobFormat`, `IJobFormat`), its own read-only endpoints and the one
  write endpoint `POST /api/job/act`.
- **Shared code comes from RoomKit only.** Never copy RoomKit's (or ControlRoom's) source into this repo. A change
  that belongs to every room goes to RoomKit; PlayRoom takes a new package version.
- **Identity, which must never clash with ControlRoom:** port `8110`, data folder
  `~/Library/Application Support/PlayRoom/` (token `access-token`), LaunchAgent labels `local.playroom.server` and
  `local.playroom.updater`, release repository `nothisisnotdaniel/playroom` (public: the installer and updater read it without a token),
  release archives `playroom-*`, Windows tasks prefixed `PlayRoom`. These values sit in `PlayRoomApp.Options` and
  in the app block at the top of each script in `scripts/`; change them together.
- **Factory root:** always given with `--FactoryRoot <path>` (there is no parent-folder default: PlayRoom does not
  live inside the factory root). Jobs are `<root>/factory/jobs/<id>/state.json` with ids matching
  `\A[0-9]{3,6}-[a-z0-9-]{1,80}\.[0-9a-f]{32}\z`; games are top-level folders with `CLAUDE.md` and a `backlog.md` or a GitHub backlog row.
  The meaning of every field and record is in GameFactory's `docs/design.md`.
- **Read-only toward the factory, except a job's request file:** PlayRoom never writes `state.json`, job records,
  playtest files or assets. The one write into a job folder is `factory/jobs/<id>/human.json` (ControlRoom's request
  format, `JobAction`): `POST /api/job/act` (`JobActEndpoint`, one server-wide `JobActLock`) writes it for a
  `needs-human` job (approve or rework with a note) or deletes it (cancel), through `SafeFileWriter` only, never
  through a symlink; the next `/game` session acts on it (`/game approve` and `/game rework` still work). The other
  writes are RoomKit's own backlog edits and capture drafts; an edit of a backlog kept on GitHub goes through the
  factory's `job.py` and never into its local files (`docs/backlog.md`). Git runs only through RoomKit or with fixed argument lists
  (`ArgumentList`), never through a shell, and never with input from a request except validated names.
- **Endpoints (all behind the token; all `GET` except `POST /api/job/act`, mapped with `RoomRoutes.MapPost`):**
  `/api/status`, `/api/releases`, `/api/board` (a `needs-human` job carries `request`), `/api/changes` (the jobs
  fingerprint watches `state.json` and `human.json`), `/api/job?id=` (with `request`, the parsed `human.json`),
  `/api/job/act` (body `{"id","action","round"[,"note"]}`, JSON, at most 8 KiB), `/api/shot?id=&round=&name=` (a PNG from `round-<n>/shots/`, names checked, no symlinks),
  `/api/games`, `/api/assets?project=` and `/api/week[?week=YYYYWW]` (the weekly plan resolved in process by
  RoomKit's `WeekPlanReader`, never Python; plans from `FACTORY_PLANS_DIR`, default `<root>/plans`; today is the DI
  `TimeProvider`'s local date). The app badge (`WeekBadge`, set with `SetPushBadge` in `PlayRoomApp.AddServices`,
  which both `Program.cs` and `ServerApp` pass) counts the current week's open tasks you own.
- **Web app:** `src/PlayRoom.Server/wwwroot/` (`app.js`, `board.js`, `act.js`, `play.js`, `room.js` and the rest).
  `act.js` (after `board.js`) draws the "Your decision" section of a `needs-human` job; a live refresh of the job
  page waits while it is in use (`jobDecisionBusy`). Shots are
  fetched with the token and drawn on a `<canvas>`, because RoomKit's CSP allows only `img-src 'self'`. Any change
  to a shell file (the files `room.js` lists) needs a new `CacheVersion` in `room.js` and a new line
  `<version> <sha256>` in `tests/PlayRoom.Server.Tests/shell-cache.ledger`; the failing test prints the hash.
- **Icons** are drawn by code: `python3 tools/make-icons.py` writes `wwwroot/icons/*.png`. Don't hand-edit them.
- **Test command:** `dotnet test PlayRoom.slnx`
- **Commands:** `dotnet build PlayRoom.slnx` (0 warnings: warnings are errors), `dotnet test PlayRoom.slnx`, and
  `dotnet run --project src/PlayRoom.Server -- --FactoryRoot <root>` to run it (http://127.0.0.1:8110/).
  `dotnet run --project src/PlayRoom.Server -- token` prints the access token.
- **Tests** build fake factory roots in temp folders (`TempFactoryRoot`, `GameSamples`), with fake job folders,
  records and PNG shots, and never read a real factory root or the user's token. `job.py` is always a fake
  (`FakeJobRunner`).
- **Git:** work lands on `develop`; `main` holds releases only. The remote is `nothisisnotdaniel/playroom`.
- **Releases:** `.github/workflows/release.yml` (macOS osx-arm64 only). A push to `develop` makes a prerelease
  `vX.Y.(Z+1)-develop.<run>`; a merged pull request from `develop` into `main` titled `release vX.Y.Z` makes a release.
  The workflow downloads the RoomKit version pinned in `PlayRoom.Server.csproj` from RoomKit's GitHub release (checked
  against its `SHA256SUMS` and attestation) into the folder feed. A new RoomKit means: bump the version in the csproj,
  put the `.nupkg` in the local feed (`gh release download v<version> --repo nothisisnotdaniel/roomkit`), and take
  over the package's `scripts/` keeping each app block. Builds are unsigned until `signing-cert.sha1` is committed.
  `.github/workflows/pull-request.yml` runs the same tests (the `macos` job's `Set up .NET`, `Fetch RoomKit` and
  `Test` steps, copied unchanged) on every pull request into `develop` or `main` as one check, `PR tests`, to require
  in branch protection. Change those steps in both workflows together; `PullRequestWorkflowTests` compares them.
  `.github/CODEOWNERS` makes GitHub ask the owner for a review when a pull request changes `/.github/`,
  `/signing-cert.sha1` or `/scripts/updater.sh`; it only asks, the review is not required yet.

## Docs
Read only the ones your job touches; new feature detail goes there, not into this file.
- [docs/backlog.md](docs/backlog.md): file and GitHub backlogs, reading, writes, which views read GitHub, reasons and texts, live updates, search project, test fakes.

## Lessons
- When adding a chip, tab or button to a row, give it a gap and check it wraps cleanly at 375 px wide.
