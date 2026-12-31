# Backlogs: files and GitHub

The Backlogs and story pages read and change backlogs only through RoomKit (`/api/backlogs`, `/api/story`,
`/api/backlog/change`). PlayRoom adds the fixed texts, the page behaviour below, the factory's entry in
`/api/changes` and its own views, which show the same backlogs.

## Where a backlog lives

- A project is on GitHub when its row in `<root>/factory/projects.json` says `"backlog": "github"`. That holds for the
  `factory` row too. Its local `backlog.md` and `backlog/` are then frozen: never read, never written.
- Every other project's backlog is still its `backlog.md`, read and committed by RoomKit as before.
- The board (with its feel checks), the job page, Releases, This week, the push badge and the games and assets lists
  follow the same rule (see "PlayRoom's own views").

## Reading

RoomKit's watcher runs `job.py backlog show --project=<P> --stories` for each GitHub project once at start and then
every 30 seconds, and keeps the answer in memory (`GithubBacklogReader`). No request runs `job.py`; only RoomKit's
re-read after a write comes on top. A read that fails after a good one makes the backlog unreadable until the next
good one: PlayRoom shows what RoomKit reports and keeps no older items.

The root's `job.py` must know `backlog show --stories` and the edit commands. With an older one every GitHub backlog
shows the failed text.

## PlayRoom's own views

Each request takes one `GithubBacklogReader.Snapshot()` and passes it down, so all parts of an answer agree;
`ViewBacklog` picks the snapshot or the file. No view runs `job.py`, and only the two reasons (`loading`,
`github_failed`) reach the page, never `job.py`'s error.

| View | Read | While unread |
|---|---|---|
| `/api/board`, the feel checks | the GitHub `[h]` items | no tasks; `unread` has `{project, reason}`, and the section shows one line with the project and the Backlogs page's text |
| `/api/job`, the follow-up | the item with that title | `followUp` has `reason`, no number or mark; the page says "couldn't read the backlog" |
| `/api/releases` | the merged job's category | no category, so a minor version is suggested; tag, commits and log are unchanged |
| `/api/week`, the push badge | the plan's refs | `502` with `reason`, and This week shows only that text; no badge |
| `/api/games`, `/api/assets` | the number of feel checks | the game stays listed, `feelChecks` is `null` with `backlogReason`; the card shows the text |

- A project folder with a GitHub row is a game even without a `backlog.md`; `factory` never is.
- A GitHub feel check has no `what` or `run`: RoomKit gives an app no access to the story texts. Its title links to the
  story, which has both.

## Search

The search covers the project in the Backlogs picker. `updateSearchProject` (`app.js`) passes it to RoomKit's
`setRoomKitSearchProject` only when it changed, because the call runs an entered search again.

## Writes

An edit of a GitHub backlog is one `job.py` command (for example `backlog title`, `backlog story` with the text on
standard input, `backlog drop`), run by RoomKit. Local files stay as they are. Drop is offered in edit mode for a
suggested (`[?]`), an approved (`[ ]`) and a user (`[h]`) item, and in the story of a `[?]` or `[h]` item. It removes
the item with its story; an `[h]` task is removed without being marked as done.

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
- The feel checks, Games, This week and the job page fetch themselves again on every live check while their last answer
  had an unread backlog (`refreshUnreadView` in `app.js`, on RoomKit's `backlogChecked` hook), with no timer of their
  own. An unchanged answer leaves the page alone (This week only rewrites its same reason line), and the job page waits while "Your decision" is in use.
- Once read, Games, This week and the job page don't follow later backlog changes until they are opened again.
- An answer asked for before the first live check may be older than that check's baseline, so an unread one is marked
  to be fetched once more (`recheckUnread`, `loadStory`).

## Tests

- `ServerFactory` always replaces RoomKit's `IJobPyRunner` with `FakeJobRunner`: GitHub backlogs in memory, every call
  recorded, no process.
- `GithubSetup` is the shared root with GitHub rows over different frozen files, the fake runner and the clock; its
  waits (`WaitReadable`, `WaitReason`, `NextRead`) are bounded.
- `TempFactoryRoot.AddProjectRows` writes `projects.json`; `ManualClock` drives the 30-second reads. RoomKit skips a
  tick while a round is still ending, so a test advances until the next read has started and never assumes one step.
