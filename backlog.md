# PlayRoom backlog

`/factory next --project PlayRoom` runs the first open item, checks it off and records the job id.
Each item is a user story in its own file under `backlog/`, numbered `NNN-slug.md`; the line links it as `#N`.
The order of the lines is the priority. Add items with `python3 factory/tools/job.py add --project PlayRoom '<json>'`
(or by hand: write the story file first, then the line), and keep a number once it is given.
Each story has one `Category: <name>` line after its story sentence, one of: feature, bug, security, ux, ui, tidy-up, test, ci, docs.
`- [?]` items are follow-ups the factory proposed: change `[?]` to `[ ]` to approve one, or delete the line and its file.
`- [h]` items are tasks for you. `(after: #3)` waits until item 3 is done; `(after: Times#5)` names another project's item.
- [h] [#1](backlog/001-try-playroom-on-the-phone-against.md) Try PlayRoom on the phone against the sandbox jobs
- [x] [#2](backlog/002-approve-or-rework-a-needs-human.md) Approve or rework a needs-human job from the phone → 569-phone-approve-rework.910dc2c4e9e44b2c87166114aa3c87a3
- [ ] [#3](backlog/003-show-the-number-of-blocked-jobs.md) Show the number of blocked jobs as the app badge on the iPhone
- [ ] [#4](backlog/004-move-history-and-health-behind-a.md) Move History and Health behind a More menu in the tab bar
- [ ] [#5](backlog/005-show-when-the-updater-last-checked.md) Show when the updater last checked for updates
- [ ] [#6](backlog/006-show-each-game-s-ci-status.md) Show each game's CI status in the Health view
- [x] [#7](backlog/007-this-week-view-and-badge-from.md) This week view and badge from the weekly plan (after: factory#102; factory#129; RoomKit#21) → 558-this-week-view.bd0b1859d03c4922a01743b8992615d9
- [ ] [#8](backlog/008-read-the-backlog-through-the-factory.md) Read the backlog through the factory's job.py (after: factory#115; RoomKit#18)
- [x] [#9](backlog/009-run-the-tests-on-pull-requests.md) Run the tests on pull requests → 530-pr-tests.c6fb43f90a324c1583e4cdb3ff2c7489
- [?] [#10](backlog/010-retry-button-when-the-week-plan.md) Retry button when the week plan cannot be read
- [h] [#11](backlog/011-check-the-seven-bottom-tabs-on.md) Check the seven bottom tabs on a narrow phone
