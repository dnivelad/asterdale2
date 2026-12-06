"use strict";

// Visual IVR client: joins a live call with its access code, renders the current menu,
// and sends taps back as menu choices. Voice and screen stay in step through the server.

const $ = (id) => document.getElementById(id);
const STATUS_TEXT = {
  inMenu: "In menu",
  transferring: "Connecting…",
  connectedToAgent: "With an agent",
  ending: "Ending",
  ended: "Ended",
};

let session = null;   // last SessionView from the server
let busy = false;     // a tap is in flight

const connection = new signalR.HubConnectionBuilder()
  .withUrl("/hub")
  .withAutomaticReconnect()
  .build();

connection.on("sessionUpdated", (view) => {
  if (session && view.id === session.id) render(view);
});

connection.onreconnecting(() => setConn("reconnecting"));
connection.onreconnected(async () => {
  setConn("online");
  if (session) {
    const view = await connection.invoke("Rejoin", session.id);
    if (view) render(view);
  }
});
connection.onclose(() => setConn("offline"));

function setConn(state) {
  const el = $("conn");
  el.textContent = state;
  el.dataset.state = state;
}

async function start() {
  try {
    await connection.start();
    setConn("online");
  } catch {
    setConn("offline");
    setTimeout(start, 3000);
    return;
  }
  // Links like /?code=1234 (e.g. sent by SMS later) join straight away.
  const code = new URLSearchParams(location.search).get("code");
  if (code) join(code);
}

async function join(code) {
  $("join-error").hidden = true;
  const view = await connection.invoke("Join", code.trim());
  if (!view) {
    $("join-error").textContent = "No active call with that code. Check the digits, or call again.";
    $("join-error").hidden = false;
    return;
  }
  render(view);
  $("join").hidden = true;
  $("call").hidden = false;
}

async function choose(key) {
  if (busy || !session) return;
  busy = true;
  document.querySelectorAll("#options button").forEach((b) => (b.disabled = true));
  try {
    await connection.invoke("Select", session.id, key);
  } finally {
    busy = false;
    // The server answers with sessionUpdated; re-render to re-enable buttons either way.
    render(session);
  }
}

function render(view) {
  session = view;
  const node = view.node;

  $("flow-name").textContent = view.flowName;
  $("node-title").textContent = view.status === "ended" ? "Call ended" : node.title;
  $("status").textContent = STATUS_TEXT[view.status] ?? view.status;
  $("status").dataset.status = view.status;

  $("notice").hidden = !view.notice;
  $("notice").textContent = view.notice ?? "";

  const inMenu = view.status === "inMenu";
  $("menu").hidden = !inMenu;
  $("waiting").hidden = !(view.status === "transferring" || view.status === "connectedToAgent" || view.status === "ending");
  $("ended").hidden = view.status !== "ended";

  if (view.status === "transferring") $("waiting-text").textContent = `${node.prompt} We'll ring an agent for you.`;
  if (view.status === "connectedToAgent") $("waiting-text").textContent = "You're connected. Keep talking on your phone.";
  if (view.status === "ending") $("waiting-text").textContent = node.prompt;

  const list = $("options");
  list.replaceChildren(
    ...node.options.map((o) => {
      const li = document.createElement("li");
      const btn = document.createElement("button");
      btn.type = "button";
      btn.disabled = busy || !inMenu;
      btn.innerHTML = `<span class="key"></span><span class="label"></span>`;
      btn.querySelector(".key").textContent = o.key;
      btn.querySelector(".label").textContent = o.label;
      btn.addEventListener("click", () => choose(o.key));
      li.append(btn);
      return li;
    })
  );
  $("node-prompt").textContent = node.prompt;

  $("history").replaceChildren(
    ...view.history.map((h) => {
      const li = document.createElement("li");
      const via = h.source === "screen" ? "tapped" : h.source === "keypad" ? "pressed" : "";
      li.textContent = h.title;
      if (h.key) {
        const tag = document.createElement("span");
        tag.className = "via";
        tag.textContent = `${via} ${h.key}`;
        li.append(tag);
      }
      return li;
    })
  );
}

$("join-form").addEventListener("submit", (e) => {
  e.preventDefault();
  join($("code").value);
});
$("repeat").addEventListener("click", () => session && connection.invoke("Repeat", session.id));
$("restart").addEventListener("click", () => {
  session = null;
  $("code").value = "";
  $("call").hidden = true;
  $("join").hidden = false;
  history.replaceState(null, "", location.pathname);
});

start();
