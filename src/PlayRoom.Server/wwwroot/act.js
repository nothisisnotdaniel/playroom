"use strict";

// The "Your decision" section on the page of a needs-human job. Loaded after board.js, which calls
// renderJobDecision while it builds the job page and jobDecisionBusy before a live refresh rebuilds it.
// Approve and Rework only ask the server to write the job's human.json; nothing happens until the next /game session
// for the game runs and picks it up. Cancel request deletes that file again. Everything is built with createElement
// and textContent; fixed texts only, never server or exception text.

const ActTexts = {
  heading: "Your decision",
  hintStart: "Nothing happens until the next /game session for ",
  hintEnd: " runs.",
  approve: "Approve",
  confirmApprove: "Approve this job? The next /game session for this game may merge it.",
  noteLabel: "Rework note",
  noteHint: "Sent back as one line, at most 1,000 characters.",
  noteTooLong: "Shorten your note to 1,000 characters or fewer.",
  send: "Send",
  waitingStart: "Waiting for the next /game session for ",
  approveSent: "Approve",
  reworkSent: "Rework",
  sent: " sent ",
  unreadable: "A request file for this job is there, but PlayRoom can't read it.",
  cancel: "Cancel request",
  cancelled: "Request cancelled.",
  thisGame: "this game",
};

// One fixed text per error code of /api/job/act; any other answer gets the generic text.
const ActErrors = {
  invalid: "The server refused this request. Write one line of text, at most 1,000 characters.",
  "not found": "This job is gone.",
  not_waiting: "This job no longer waits for you.",
  changed: "The job changed since this page was loaded. Look again, then decide.",
  pending: "A request for this job is already waiting.",
  not_pending: "There is no request to cancel.",
  write_failed: "Can't write the request file on the Mac.",
  unreachable: "Can't reach the server. Try again.",
  failed: "Something went wrong. Try again.",
};

const ActRoute = "/api/job/act";
const ActNoteMaxLength = 1000;

// True while a POST is in flight: the note is read-only and every button off.
let actSending = false;
// A notice kept for the next rendering of the same job's section (after a reload that follows an action).
let actNotice = null;

function actNote() {
  return document.getElementById("act-note");
}

// The note as the server cleans it (BacklogEditor.CleanNote): whitespace runs become one space, then trimmed; its
// length counts Unicode scalars, not UTF-16 units.
function actNoteState(value) {
  const text = String(value).replace(/\s+/gu, " ").trim();
  const length = [...text].length;
  return { text, empty: length === 0, tooLong: length > ActNoteMaxLength };
}

// True while the section is in use: a POST in flight, the note box or a button of the section focused, or a note
// typed. A live refresh then waits (board.js), so it never wipes a draft.
function jobDecisionBusy() {
  const section = document.getElementById("act");
  if (!section) {
    return false;
  }
  const note = actNote();
  return actSending || section.contains(document.activeElement) || (note !== null && !actNoteState(note.value).empty);
}

function actLocalTime(text) {
  const date = new Date(text);
  if (Number.isNaN(date.getTime())) {
    return "";
  }
  return date.toLocaleString(undefined, { dateStyle: "medium", timeStyle: "short" });
}

function showActStatus(text, error) {
  const status = document.getElementById("act-status");
  if (!status) {
    return;
  }
  status.textContent = text;
  status.className = error ? "error act-status" : "status act-status";
  status.hidden = text === "";
}

function setActButtons() {
  const note = actNote();
  if (note) {
    note.readOnly = actSending;
  }
  for (const button of document.querySelectorAll("#act button")) {
    button.disabled = actSending || (button.id === "act-send" && !actSendAllowed());
  }
}

function actSendAllowed() {
  const note = actNote();
  if (!note) {
    return false;
  }
  const state = actNoteState(note.value);
  return !state.empty && !state.tooLong;
}

// Sends one action for the open job. On success the page reloads so the section shows what the server holds now.
// A failed Approve or Cancel reloads too, with the error kept; a failed Rework keeps the draft and the error in place.
async function sendJobAction(job, body) {
  if (actSending) {
    return;
  }
  const id = asText(job.id);
  actSending = true;
  setActButtons();
  showActStatus("", false);
  let response = null;
  let data = null;
  try {
    response = await authFetch(ActRoute, {
      method: "POST",
      cache: "no-store",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(Object.assign({ id, round: asNumber(job.round) || 0 }, body)),
    });
    data = await response.json();
  } catch {
    // No answer: the server is unreachable (or the token was refused and the token view is shown). An answer that
    // is not JSON keeps the generic text.
  }
  actSending = false;
  if (openJobId !== id) {
    return;
  }
  const ok = response !== null && response.ok;
  if (ok) {
    const note = actNote();
    if (note) {
      note.value = "";
    }
    actNotice = body.action === "cancel" ? { id, text: ActTexts.cancelled, error: false } : null;
    loadJob(id, true, true);
    pollBoard();
    return;
  }
  setActButtons();
  if (response === null && tokenViewShown()) {
    return;
  }
  const code = response === null ? "unreachable" : data && data.error;
  const text = typeof code === "string" && Object.prototype.hasOwnProperty.call(ActErrors, code)
    ? ActErrors[code]
    : ActErrors.failed;
  showActStatus(text, true);
  if (body.action === "rework") {
    // The draft stays; the page catches up once the note is cleared or left (releaseHeldJobRefresh). Until then it
    // may show an old view even when the job no longer needs you: the draft matters more.
    jobRefreshHeld = true;
  } else if (response !== null) {
    // The page may be out of date (another request, another stage): show what the server holds, with the error.
    actNotice = { id, text, error: true };
    loadJob(id, true, true);
    pollBoard();
  }
}

function actButton(text, className, onClick) {
  const button = element("button", "edit-button " + className, text);
  button.type = "button";
  button.addEventListener("click", () => {
    if (!button.disabled && !actSending) {
      onClick();
    }
  });
  return button;
}

function actProject(job) {
  return asText(job.project) || ActTexts.thisGame;
}

// A waiting request: the fixed waiting text with its local time, the note as text, and Cancel request.
function renderActPending(section, job, request) {
  const action = asText(request.action);
  if (action === "approve" || action === "rework") {
    const label = action === "approve" ? ActTexts.approveSent : ActTexts.reworkSent;
    const when = actLocalTime(asText(request.requested));
    section.appendChild(element("p", "act-waiting",
      ActTexts.waitingStart + actProject(job) + ": " + label + (when ? ActTexts.sent + when : "")));
    const note = asText(request.note);
    if (action === "rework" && note) {
      section.appendChild(element("p", "act-note-text", note));
    }
  } else {
    section.appendChild(element("p", "error act-waiting", ActTexts.unreadable));
  }
  const row = element("div", "act-row");
  row.appendChild(actButton(ActTexts.cancel, "edit-danger act-cancel", () => sendJobAction(job, { action: "cancel" })));
  section.appendChild(row);
}

// Approve (behind a confirm), and Rework with a note box whose Send stays off while the note is blank or too long.
function renderActChoices(section, job) {
  section.appendChild(element("p", "act-hint", ActTexts.hintStart + actProject(job) + ActTexts.hintEnd));
  const approveRow = element("div", "act-row");
  approveRow.appendChild(actButton(ActTexts.approve, "edit-primary act-approve", () => {
    if (window.confirm(ActTexts.confirmApprove)) {
      sendJobAction(job, { action: "approve" });
    }
  }));
  section.appendChild(approveRow);

  const label = element("label", "act-label", ActTexts.noteLabel);
  label.htmlFor = "act-note";
  const note = element("textarea", "act-note");
  note.id = "act-note";
  note.rows = 3;
  note.spellcheck = true;
  note.setAttribute("autocapitalize", "sentences");
  const hint = element("p", "act-hint", ActTexts.noteHint);
  hint.id = "act-note-hint";
  hint.setAttribute("aria-live", "polite");
  note.setAttribute("aria-describedby", hint.id);
  const send = actButton(ActTexts.send, "act-send", () => {
    const state = actNoteState(note.value);
    if (!state.empty && !state.tooLong) {
      sendJobAction(job, { action: "rework", note: state.text });
    }
  });
  send.id = "act-send";
  send.disabled = true;
  note.addEventListener("input", () => {
    const state = actNoteState(note.value);
    send.disabled = actSending || state.empty || state.tooLong;
    if (state.tooLong) {
      note.setAttribute("aria-invalid", "true");
    } else {
      note.removeAttribute("aria-invalid");
    }
    const text = state.tooLong ? ActTexts.noteTooLong : ActTexts.noteHint;
    if (hint.textContent !== text) {
      hint.textContent = text;
      hint.className = state.tooLong ? "act-hint act-hint-error" : "act-hint";
    }
  });
  const sendRow = element("div", "act-row");
  sendRow.appendChild(send);
  section.append(label, note, hint, sendRow);
}

// The section for a needs-human job (data is the /api/job answer), or null for any other stage.
function renderJobDecision(data) {
  const job = data && data.job && typeof data.job === "object" ? data.job : {};
  if (asText(job.stage) !== "needs-human") {
    return null;
  }
  const request = data.request && typeof data.request === "object" ? data.request : null;
  const section = element("section", "act");
  section.id = "act";
  section.setAttribute("aria-labelledby", "act-heading");
  const heading = element("h2", "act-heading", ActTexts.heading);
  heading.id = "act-heading";
  section.appendChild(heading);
  if (request) {
    renderActPending(section, job, request);
  } else {
    renderActChoices(section, job);
  }
  const status = element("p", "status act-status");
  status.id = "act-status";
  status.setAttribute("role", "status");
  status.setAttribute("aria-live", "polite");
  status.hidden = true;
  section.appendChild(status);
  if (actNotice && actNotice.id === asText(job.id)) {
    status.textContent = actNotice.text;
    status.className = actNotice.error ? "error act-status" : "status act-status";
    status.hidden = false;
  }
  actNotice = null;
  // Leaving the section with no draft lets a held live refresh through (board.js).
  section.addEventListener("focusout", (event) => {
    if (section.contains(event.relatedTarget)) {
      return;
    }
    releaseHeldJobRefresh();
  });
  return section;
}
