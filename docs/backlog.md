# Backlogs: files and GitHub

The Backlogs and story pages read and change backlogs only through RoomKit (`/api/backlogs`, `/api/story`,
`/api/backlog/change`). PlayRoom adds the fixed texts, the page behaviour below and the factory's entry in
`/api/changes`.

## Where a backlog lives

- A project is on GitHub when its row in `<root>/factory/projects.json` says `"backlog": "github"`. That holds for the
  `factory` row too. Its local `backlog.md` and `backlog/` are then frozen: never read, never written.
- Every other project's backlog is still its `backlog.md`, read and committed by RoomKit as before.
- The board (with its feel checks), the job page, Releases, This week and the games list still read the files (item #16).

## Reading

RoomKit's watcher runs `job.py backlog show --project <P> --stories` for each GitHub project once at start and then
every 30 seconds, and keeps the answer in memory (`GithubBacklogReader`). No request runs `job.py`; only RoomKit's
re-read after a write comes on top. A read that fails after a good one makes the backlog unreadable until the next
good one: PlayRoom shows what RoomKit reports and keeps no older items.

The root's `job.py` must know `backlog show --stories` and the edit commands. With an older one every GitHub backlog
shows the failed text.

## Writes

An edit of a GitHub backlog is one `job.py` command (for example `backlog title`, `backlog story` with the text on
standard input, `backlog drop`), run by RoomKit. Local files stay as they are. Drop is offered in edit mode for a
suggested (`[?]`) and an approved (`[ ]`) item, and removes the item with its story.

## Reasons and texts

| Answer | Backlogs page | Story page |
|---|---|---|
| `loading` (not read yet) | Loading the backlog… | the same (`503`) |
| `github_failed` | Couldn't read this backlog from GitHub. It will try again shortly. | the same (`503`) |
| `404` with `github_backlog` | – | This item has no story on GitHub. |
| any other failure | the older texts (`no_worktree`, `not_develop`, unreadable) | Can't load this story. |

- The texts are constants in `Texts` in `app.js`. The server's `error` and `message` of a failed read are never shown.
- An unreadable project stays in the picker and shows its text alone: no plan, groups, Add form or "No backlog lines.".

## Live updates

- `/api/changes` has a new `backlog` value for a GitHub project when its read state, items or error change.
- RoomKit lists project folders only, so `ChangesEndpoint` adds the `factory` entry when the factory's row says
  github. RoomKit has no public fingerprint of the story texts, so the entry's `stories` repeats `backlog`: a story
  edited on GitHub without a change to its item may not refresh an open factory story.
- A story page that shows the loading or failed text fetches the story again on the live check that sees the change,
  and on every later check until it gets the story or a `404` (`retryWaitingStory`). It has no timer of its own.
- An answer asked for before the first live check may be older than that check's baseline, so an unread one is marked
  to be fetched once more (`recheckUnread`, `loadStory`).

## Tests

- `ServerFactory` always replaces RoomKit's `IJobPyRunner` with `FakeJobRunner`: GitHub backlogs in memory, every call
  recorded, no process.
- `TempFactoryRoot.AddProjectRows` writes `projects.json`; `ManualClock` drives the 30-second reads. RoomKit skips a
  tick while a round is still ending, so a test advances until the next read has started and never assumes one step.
