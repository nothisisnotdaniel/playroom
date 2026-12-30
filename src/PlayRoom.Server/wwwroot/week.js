"use strict";

// The This week view (#week, #week/YYYYWW): the weekly plan as GET /api/week resolves it. Goals with their status
// first, then the tasks with their live state (yours first, done ones folded into a closed <details>), then the
// release lines. The arrows and the week list move to any week that has a plan (/api/week?week=YYYYWW). Read-only.
// Older answers are dropped by a request counter. Loaded before app.js; its functions (element, asText, asList,
// authFetch, storyHash, setWeekBadge) are only called at run time. Every text is fixed or set with textContent:
// plan texts are text, never HTML.

const WeekTexts = {
  loading: "Loading…",
  failed: "Can't read the weekly plan.",
  unreachable: "Can't reach the server.",
  noPlan: "No plan for this week",
  noPlans: "No weekly plans yet.",
  goals: "Goals",
  tasks: "Tasks",
  releases: "Releases",
  noGoals: "No goals.",
  noTasks: "No open tasks.",
  noReleases: "No releases planned.",
  done: "Done (",
  doneEnd: ")",
  previous: "Previous week",
  next: "Next week",
  pick: "Week",
  current: " (this week)",
  waitsFor: "Waits for ",
  after: "After ",
  lastTag: "Last tag ",
  noTag: "No tag yet",
  mergesOne: "1 merge since",
  mergesMany: " merges since",
  separator: " · ",
  dateSeparator: " – ",
};

const WeekApi = "/api/week";
const WeekRoute = "#week";
const WeekRoutePrefix = "#week/";
const WeekPattern = /^[0-9]{4}(0[1-9]|[1-4][0-9]|5[0-3])$/;
const WeekDatePattern = /^[0-9]{4}-[0-9]{2}-[0-9]{2}$/;
const WeekRefPattern = /^([A-Za-z0-9][A-Za-z0-9._-]*)#([0-9]{1,6})$/;
const WeekOwner = "you";
const WeekOwnerLabels = { you: "You", collaborator: "Collaborator", factory: "Factory" };
const WeekStatusChips = {
  done: "chip-pass", reached: "chip-pass", released: "chip-pass", "up-to-date": "chip-pass",
  running: "chip-changes", due: "chip-changes",
  waiting: "chip-human", blocked: "chip-human", missing: "chip-human",
  open: "chip-pending", dropped: "chip-pending",
};

let weekRequest = 0;
// The last answer said the plan needs a GitHub backlog the server has not read: refreshUnreadView (app.js) asks again.
let weekUnread = false;

// The week of a #week/YYYYWW hash; null for #week (the current week) or any other hash.
function parseWeekHash(hash) {
  if (!hash.startsWith(WeekRoutePrefix)) {
    return null;
  }
  const week = hash.slice(WeekRoutePrefix.length);
  return WeekPattern.test(week) ? week : null;
}

function isWeekHash(hash) {
  return hash === WeekRoute || parseWeekHash(hash) !== null;
}

function weekHash(week) {
  return WeekRoutePrefix + week;
}

function weekUrl(week) {
  return week === null ? WeekApi : WeekApi + "?week=" + encodeURIComponent(week);
}

// The listed weeks with every field checked; rows of another shape are left out.
function readWeeks(data) {
  return asList(data && data.weeks).filter((row) => row && typeof row.week === "string" && WeekPattern.test(row.week)
    && typeof row.from === "string" && WeekDatePattern.test(row.from)
    && typeof row.to === "string" && WeekDatePattern.test(row.to))
    .map((row) => ({ week: row.week, from: row.from, to: row.to, current: row.current === true }));
}

// The badge count of an answer for the current week: the tasks you own that are not done, 0 when no plan holds
// today, null when the answer has another shape.
function weekBadgeCount(data) {
  if (!data || typeof data !== "object") {
    return null;
  }
  if (data.plan === null) {
    return 0;
  }
  if (!data.plan || !Array.isArray(data.plan.tasks)) {
    return null;
  }
  return data.plan.tasks.filter((task) => task && task.owner === WeekOwner && task.status !== "done").length;
}

// True when the answer is the current week's: no week named, or the named week is the listed current one.
function isCurrentWeekAnswer(requested, data, weeks) {
  if (requested === null) {
    return true;
  }
  return weeks.some((row) => row.current && row.week === requested) && data.week === requested;
}

function weekStatusChip(status) {
  const text = asText(status);
  return element("span", "chip week-status " + (WeekStatusChips[text] || "chip-pending"), text);
}

function weekLabel(row) {
  return row.week.slice(0, 4) + "-W" + row.week.slice(4) + WeekTexts.separator + row.from + WeekTexts.dateSeparator
    + row.to + (row.current ? WeekTexts.current : "");
}

// Today's local date as YYYY-MM-DD, only to choose the arrows when no listed week is shown.
function weekToday() {
  const now = new Date();
  return String(now.getFullYear()).padStart(4, "0") + "-" + String(now.getMonth() + 1).padStart(2, "0") + "-"
    + String(now.getDate()).padStart(2, "0");
}

// The weeks the arrows go to: the listed neighbours of the shown week; around an unlisted week (YYYYWW sorts as
// text); or around today when no week is shown. Null at the first and last listed week.
function weekNeighbours(weeks, shown) {
  const index = weeks.findIndex((row) => row.week === shown);
  if (index >= 0) {
    return {
      previous: index > 0 ? weeks[index - 1].week : null,
      next: index < weeks.length - 1 ? weeks[index + 1].week : null,
    };
  }
  if (shown !== null) {
    const earlier = weeks.filter((row) => row.week < shown);
    const later = weeks.filter((row) => row.week > shown);
    return {
      previous: earlier.length > 0 ? earlier[earlier.length - 1].week : null,
      next: later.length > 0 ? later[0].week : null,
    };
  }
  const today = weekToday();
  const before = weeks.filter((row) => row.to < today);
  const after = weeks.filter((row) => row.from > today);
  return {
    previous: before.length > 0 ? before[before.length - 1].week : null,
    next: after.length > 0 ? after[0].week : null,
  };
}

function weekArrow(label, symbol, target) {
  const button = element("button", "week-arrow", symbol);
  button.type = "button";
  button.setAttribute("aria-label", label);
  button.disabled = target === null;
  if (target !== null) {
    button.addEventListener("click", () => {
      location.hash = weekHash(target);
    });
  }
  return button;
}

// The bar: previous arrow, the list of weeks with a plan, next arrow.
function weekBar(weeks, shown) {
  const bar = element("div", "week-bar");
  const neighbours = weekNeighbours(weeks, shown);
  bar.appendChild(weekArrow(WeekTexts.previous, "‹", neighbours.previous));
  const picker = element("select", "week-picker");
  picker.setAttribute("aria-label", WeekTexts.pick);
  if (!weeks.some((row) => row.week === shown)) {
    const none = element("option", null, WeekTexts.noPlan);
    none.value = "";
    none.selected = true;
    none.disabled = true;
    picker.appendChild(none);
  }
  for (const row of weeks) {
    const option = element("option", null, weekLabel(row));
    option.value = row.week;
    option.selected = row.week === shown;
    picker.appendChild(option);
  }
  picker.disabled = weeks.length === 0;
  picker.addEventListener("change", () => {
    if (WeekPattern.test(picker.value)) {
      location.hash = weekHash(picker.value);
    }
  });
  bar.appendChild(picker);
  bar.appendChild(weekArrow(WeekTexts.next, "›", neighbours.next));
  return bar;
}

function weekSection(title, className) {
  const section = element("section", "week-section " + className);
  section.appendChild(element("h2", "week-heading", title));
  return section;
}

function weekGoals(goals) {
  const section = weekSection(WeekTexts.goals, "week-goals");
  const rows = asList(goals).filter((goal) => goal && typeof goal.title === "string");
  if (rows.length === 0) {
    section.appendChild(element("p", "empty", WeekTexts.noGoals));
    return section;
  }
  const list = element("ul", "week-list");
  for (const goal of rows) {
    const item = element("li", "week-row");
    item.appendChild(weekStatusChip(goal.status));
    item.appendChild(element("span", "week-text", goal.title));
    if (asText(goal.note) !== "") {
      item.appendChild(element("span", "week-note", goal.note));
    }
    list.appendChild(item);
  }
  section.appendChild(list);
  return section;
}

// A plan ref as a link to its story when it is Project#N, else as text.
function weekRef(ref) {
  const match = WeekRefPattern.exec(asText(ref));
  if (match === null) {
    return element("span", "week-ref", asText(ref));
  }
  const link = element("a", "week-ref", asText(ref));
  link.href = storyHash(match[1], Number(match[2]));
  return link;
}

function weekTask(task) {
  const item = element("li", "week-row" + (task.owner === WeekOwner ? " week-mine" : ""));
  item.appendChild(weekStatusChip(task.status));
  item.appendChild(element("span", "week-text", task.text));
  const facts = element("span", "week-facts");
  facts.appendChild(element("span", "week-owner", WeekOwnerLabels[task.owner] || asText(task.owner)));
  if (typeof task.ref === "string") {
    facts.appendChild(document.createTextNode(WeekTexts.separator));
    facts.appendChild(weekRef(task.ref));
  }
  const waits = asList(task.waitsFor).filter((ref) => typeof ref === "string");
  if (waits.length > 0) {
    facts.appendChild(document.createTextNode(WeekTexts.separator + WeekTexts.waitsFor + waits.join(", ")));
  } else if (typeof task.after === "string" && task.status !== "done") {
    facts.appendChild(document.createTextNode(WeekTexts.separator + WeekTexts.after + task.after));
  }
  item.appendChild(facts);
  return item;
}

// Open tasks with yours first (plan order otherwise), then the done ones inside a closed <details>.
function weekTasks(tasks) {
  const section = weekSection(WeekTexts.tasks, "week-tasks");
  const rows = asList(tasks).filter((task) => task && typeof task.text === "string");
  const open = rows.filter((task) => task.status !== "done");
  const mine = open.filter((task) => task.owner === WeekOwner);
  const others = open.filter((task) => task.owner !== WeekOwner);
  const done = rows.filter((task) => task.status === "done");
  if (open.length === 0) {
    section.appendChild(element("p", "empty", WeekTexts.noTasks));
  } else {
    const list = element("ul", "week-list");
    for (const task of [...mine, ...others]) {
      list.appendChild(weekTask(task));
    }
    section.appendChild(list);
  }
  if (done.length > 0) {
    const fold = element("details", "week-done");
    fold.open = false;
    fold.appendChild(element("summary", "week-done-summary", WeekTexts.done + done.length + WeekTexts.doneEnd));
    const list = element("ul", "week-list");
    for (const task of done) {
      list.appendChild(weekTask(task));
    }
    fold.appendChild(list);
    section.appendChild(fold);
  }
  return section;
}

function weekRelease(release) {
  const item = element("li", "week-row");
  item.appendChild(weekStatusChip(release.status));
  const name = asText(release.project) + (typeof release.version === "string" ? " v" + release.version : "");
  item.appendChild(element("span", "week-text", name));
  const facts = [];
  facts.push(typeof release.lastTag === "string" && release.lastTag !== ""
    ? WeekTexts.lastTag + release.lastTag
    : WeekTexts.noTag);
  if (Number.isInteger(release.mergesSince) && release.mergesSince >= 0) {
    facts.push(release.mergesSince === 1 ? WeekTexts.mergesOne : release.mergesSince + WeekTexts.mergesMany);
  }
  if (typeof release.after === "string") {
    facts.push(WeekTexts.after + release.after);
  }
  item.appendChild(element("span", "week-facts", facts.join(WeekTexts.separator)));
  return item;
}

function weekReleases(releases) {
  const section = weekSection(WeekTexts.releases, "week-releases");
  const rows = asList(releases).filter((release) => release && typeof release.project === "string");
  if (rows.length === 0) {
    section.appendChild(element("p", "empty", WeekTexts.noReleases));
    return section;
  }
  const list = element("ul", "week-list");
  for (const release of rows) {
    list.appendChild(weekRelease(release));
  }
  section.appendChild(list);
  return section;
}

// The plan: goals, then tasks, then releases.
function weekPlan(plan) {
  return [weekGoals(plan.goals), weekTasks(plan.tasks), weekReleases(plan.releases)];
}

// The reason in a failed answer's body when it is one of the two fixed GitHub ones (githubReasonText), else null; the
// body's other text is never shown.
async function weekReason(response) {
  try {
    const body = await response.json();
    return body && githubReasonText(body.reason) !== null ? body.reason : null;
  } catch {
    return null;
  }
}

// Loads and shows a week: null is the current week. A week without a plan shows one plain line. A refresh
// (refreshUnreadView in app.js) keeps what is shown when the server can't be reached.
async function showWeek(week, refresh) {
  const main = document.getElementById("week");
  weekRequest += 1;
  const request = weekRequest;
  if (!refresh) {
    weekUnread = false;
  }
  if (main.childElementCount === 0) {
    main.replaceChildren(element("p", "status", WeekTexts.loading));
  }
  let response;
  let data = null;
  let reason = null;
  try {
    response = await authFetch(weekUrl(week), { cache: "no-store" });
    if (response.ok) {
      data = await response.json();
    } else if (response.status === 502) {
      reason = await weekReason(response);
    }
  } catch {
    if (request === weekRequest && !refresh && !tokenViewShown()) {
      main.replaceChildren(element("p", "error", WeekTexts.unreachable));
    }
    return;
  }
  if (request !== weekRequest) {
    return;
  }
  weekUnread = reason !== null;
  if (reason !== null) {
    main.replaceChildren(element("p", reasonClass(reason), githubReasonText(reason)));
    return;
  }
  if (response.status === 404 || response.status === 400) {
    // A week without a plan: the list is not in this answer, so fetch the current one for the bar.
    showNoPlan(main, week, request);
    return;
  }
  if (data === null || typeof data !== "object") {
    main.replaceChildren(element("p", "error", WeekTexts.failed));
    return;
  }
  const weeks = readWeeks(data);
  const shown = typeof data.week === "string" && WeekPattern.test(data.week) ? data.week : null;
  const nodes = [weekBar(weeks, shown)];
  if (data.plan && typeof data.plan === "object") {
    nodes.push(...weekPlan(data.plan));
  } else {
    nodes.push(element("p", "empty week-none", weeks.length === 0 ? WeekTexts.noPlans : WeekTexts.noPlan));
  }
  main.replaceChildren(...nodes);
  if (isCurrentWeekAnswer(week, data, weeks)) {
    setWeekBadge(data);
  }
}

// A named week without a plan: the bar from the current week's list, and the plain line.
async function showNoPlan(main, week, request) {
  let weeks = [];
  try {
    const response = await authFetch(WeekApi, { cache: "no-store" });
    if (response.ok) {
      weeks = readWeeks(await response.json());
    }
  } catch {
    weeks = [];
  }
  if (request !== weekRequest) {
    return;
  }
  main.replaceChildren(weekBar(weeks, week), element("p", "empty week-none", WeekTexts.noPlan));
}
