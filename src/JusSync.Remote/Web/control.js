"use strict";

const byId = id => document.getElementById(id);
const invite = new URLSearchParams(location.hash.slice(1));
const sid = invite.get("sid");
const token = invite.get("token");
const hasInvite = Boolean(sid && token);
const outputCards = new Map();
const delayNumber = new Intl.NumberFormat("pt-BR", { maximumFractionDigits: 2, useGrouping: false });
const delayLabel = value => "+" + delayNumber.format(value) + " ms";
let socket;
let lastState;
let retry;
let watchdog;
let online = false;
let live = false;
let suspended = false;
let ended = false;
let networkEpoch = 0;
let httpSending = false;
const httpQueue = [];

function connection(text, connected) {
  online = connected;
  byId("connection").textContent = text;
  byId("connection").classList.toggle("live", connected);
}

function feedback(message = "") {
  byId("commandError").textContent = message;
  byId("commandError").hidden = !message;
}

function showPair(showForm, message) {
  byId("pairUi").hidden = false;
  byId("pairForm").hidden = !showForm;
  byId("pairHint").textContent = message;
  byId("controls").hidden = true;
  connection("Aguardando pareamento", false);
}

function sessionEnded() {
  ended = true;
  live = false;
  lastState = undefined;
  httpQueue.length = 0;
  clearTimeout(retry);
  clearTimeout(watchdog);
  socket?.close();
  showPair(false, "Abra Conectar celular no notebook e leia um QR novo. O pareamento anterior terminou.");
}

function showState(state) {
  lastState = state;
  byId("pairUi").hidden = true;
  byId("controls").hidden = false;
  connection("Conectado", true);
  render(state);
}

async function request(path, options = {}) {
  const controller = new AbortController();
  const timeout = setTimeout(() => controller.abort(), 4500);
  try {
    const response = await fetch(path, { ...options, cache: "no-store", signal: controller.signal });
    return { status: response.status, data: await response.json().catch(() => null), ok: response.ok };
  } finally {
    clearTimeout(timeout);
  }
}

function watch() {
  if (suspended || ended) return;
  clearTimeout(retry);
  const epoch = ++networkEpoch;
  if (typeof WebSocket === "function") {
    const ws = new WebSocket("ws://" + location.host + "/ws");
    socket = ws;
    ws.onmessage = event => {
      if (epoch !== networkEpoch || suspended || ended) return;
      const message = JSON.parse(event.data);
      if (message.type === "state") {
        live = true;
        showState(message.state);
        clearTimeout(watchdog);
        watchdog = setTimeout(() => {
          if (epoch !== networkEpoch || suspended || ended) return;
          live = false;
          ws.onclose = null;
          ws.onmessage = null;
          ws.close();
          clearTimeout(retry);
          void poll(epoch);
        }, 7500);
      } else if (message.type === "ack" && !message.result.ok) {
        feedback(message.result.error);
      }
    };
    ws.onclose = () => {
      if (epoch !== networkEpoch || suspended || ended) return;
      live = false;
      clearTimeout(watchdog);
      clearTimeout(retry);
      void poll(epoch);
    };
  }
  retry = setTimeout(() => void poll(epoch), 550);
}

async function poll(epoch) {
  if (epoch !== networkEpoch || suspended || ended || live) return;
  if (!httpSending) {
    try {
      const response = await request("/state");
      if (epoch !== networkEpoch || suspended || ended || live) return;
      if (response.status === 401) {
        sessionEnded();
        return;
      }
      if (!response.ok || !response.data) throw new Error("Estado indisponível");
      if (!httpSending) showState(response.data);
    } catch {
      if (epoch === networkEpoch && !suspended && !ended && !live) connection("Reconectando", false);
    }
  }
  if (epoch === networkEpoch && !suspended && !ended && !live) {
    clearTimeout(retry);
    retry = setTimeout(() => void poll(epoch), 800);
  }
}

function send(action, options = {}) {
  if (!online) {
    feedback("O controle está reconectando ao notebook. Tente novamente quando voltar.");
    return;
  }
  feedback();
  const command = { action, ...options };
  if (live && socket?.readyState === WebSocket.OPEN) {
    socket.send(JSON.stringify(command));
    return;
  }
  const previous = httpQueue.at(-1);
  if ((action === "setDelay" || action === "setVolume") && previous?.action === action && previous.id === command.id)
    httpQueue[httpQueue.length - 1] = command;
  else if (httpQueue.length < 24)
    httpQueue.push(command);
  else {
    feedback("Aguarde a aplicação dos ajustes anteriores.");
    return;
  }
  if (!httpSending) void sendHttpQueue();
}

async function sendHttpQueue() {
  httpSending = true;
  try {
    while (httpQueue.length && !suspended && !ended) {
      const response = await request("/command", {
        method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify(httpQueue.shift())
      });
      if (response.status === 401) {
        sessionEnded();
        return;
      }
      if (!response.ok || !response.data) throw new Error("Comando indisponível");
      if (!live && !suspended && !ended) showState(response.data.state);
      if (!response.data.result.ok) feedback(response.data.result.error);
    }
  } catch {
    httpQueue.length = 0;
    feedback("O notebook parou de responder ao comando. Confira o estado antes de repetir.");
  } finally {
    httpSending = false;
  }
}

function makeCard(id) {
  const card = byId("output").content.firstElementChild.cloneNode(true);
  const step = card.querySelector(".step");
  for (const button of card.querySelectorAll("[data-direction]"))
    button.onclick = () => send("adjustDelay", { id, value: Number(button.dataset.direction) * Number(step.value) });

  const entry = card.querySelector(".delayEntry");
  const error = card.querySelector(".delayError");
  entry.addEventListener("input", () => {
    entry.dataset.edited = "yes";
    error.hidden = true;
  });
  entry.addEventListener("keydown", event => {
    if (event.key !== "Escape") return;
    delete entry.dataset.edited;
    error.hidden = true;
    const output = lastState?.outputs.find(output => output.id === id);
    if (output) entry.value = delayNumber.format(output.delayMs);
  });
  card.querySelector(".delayForm").onsubmit = event => {
    event.preventDefault();
    const text = entry.value.trim();
    const value = Number(text.replace(",", "."));
    if (!/^\+?(?:\d+(?:[,.]\d{0,2})?|[,.]\d{1,2})$/.test(text) || value < 0 || value > 2000) {
      error.textContent = "Use de 0 a 2.000 ms, com até duas casas decimais.";
      error.hidden = false;
      entry.focus();
      return;
    }
    error.hidden = true;
    entry.value = delayNumber.format(value);
    delete entry.dataset.edited;
    send("setDelay", { id, value });
  };
  for (const [input, action, valueLabel, format] of [
    [card.querySelector(".delay"), "setDelay", ".delayValue", delayLabel],
    [card.querySelector(".volume"), "setVolume", ".volumeValue", n => n + "%"]
  ]) {
    let pending;
    let value;
    function flush() {
      if (pending === undefined) return;
      clearTimeout(pending);
      pending = undefined;
      if (card.isConnected) send(action, { id, value });
    }
    input.addEventListener("input", () => {
      value = Number(input.value);
      card.querySelector(valueLabel).textContent = format(value);
      pending ??= setTimeout(flush, 80);
    });
    input.addEventListener("change", flush);
    input.addEventListener("pointerdown", () => input.dataset.dragging = "yes");
    for (const event of ["pointerup", "pointercancel", "blur"])
      input.addEventListener(event, () => delete input.dataset.dragging);
  }
  card.querySelector(".mute").onclick = () => {
    const output = lastState?.outputs.find(output => output.id === id);
    if (output) send("setMuted", { id, value: output.muted ? 0 : 1 });
  };
  card.querySelector(".remove").onclick = () => {
    const output = lastState?.outputs.find(output => output.id === id);
    if (output && window.confirm("Remover " + output.name + " das saídas do Jus Sync?")) send("removeOutput", { id });
  };
  byId("outputs").append(card);
  return card;
}

function options(id, choices, placeholder) {
  const select = byId(id);
  const key = JSON.stringify(choices);
  if (key === select.dataset.options) return;
  const previous = select.value;
  select.replaceChildren(new Option(placeholder, ""), ...choices.map(choice => new Option(choice.label, choice.value)));
  if (choices.some(choice => choice.value === previous)) select.value = previous;
  select.dataset.options = key;
}

function deviceOptions(id, choices, placeholder) {
  options(id, choices.map(choice => ({ label: choice.name + " · " + choice.type, value: choice.id })), placeholder);
}

function render(state) {
  const panel = state.panel;
  byId("host").textContent = state.host;
  const active = state.outputs.filter(output => output.active).length;
  byId("summary").textContent = active === 1 ? "1 dispositivo conectado" : active + " dispositivos conectados";
  byId("status").textContent = state.status;
  byId("guide").hidden = !state.calibrating;
  byId("click").textContent = state.tone === "click" ? "Parar teste de clique" : "Tocar teste de clique";
  byId("calibrate").disabled = active < 2 || state.calibrating;
  byId("click").disabled = active === 0 && state.tone !== "click";
  byId("save").disabled = state.outputs.length === 0;
  byId("legacyStop").hidden = Boolean(panel);
  byId("legacyStop").disabled = !state.running;
  byId("stop").disabled = !state.running;
  byId("empty").hidden = state.outputs.length > 0;
  for (const section of ["transport", "priority", "devices", "inputs"]) byId(section).hidden = !panel;
  if (panel) {
    byId("start").disabled = !panel.canStart || (state.running && !state.testOnly);
    byId("version").textContent = "Jus Sync " + panel.version;
    if (document.activeElement !== byId("mode")) byId("mode").value = state.mode;
    byId("priorityHint").hidden = state.mode === "together";
    byId("selectPair").disabled = !panel.canSelectPair;
    deviceOptions("candidates", panel.candidates, panel.candidates.length ? "Escolha uma saída" : "Nenhuma saída disponível");
    byId("candidates").disabled = !panel.candidates.length;
    byId("addOutput").disabled = !byId("candidates").value;
    deviceOptions("source", panel.sources, "Selecione uma origem ativa");
    if (document.activeElement !== byId("source")) byId("source").value =
      panel.sources.some(source => source.id === panel.sourceId) ? panel.sourceId : "";
    if (document.activeElement !== byId("inputMode")) byId("inputMode").value = panel.inputMode;
    byId("source").disabled = state.running;
    byId("inputMode").disabled = state.running;
    byId("inputHint").hidden = !state.running;
  }

  for (const [id, card] of outputCards) {
    if (!state.outputs.some(o => o.id === id)) {
      card.remove();
      outputCards.delete(id);
    }
  }
  for (const [index, output] of state.outputs.entries()) {
    const card = outputCards.get(output.id) || makeCard(output.id);
    outputCards.set(output.id, card);
    const container = byId("outputs");
    if (container.children[index] !== card) container.insertBefore(card, container.children[index] || null);
    card.querySelector("h3").textContent = output.name;
    const reference = output.included && output.reference && output.active;
    card.querySelector(".kind").textContent = output.type + (reference ? " · Referência" : "");
    const status = card.querySelector(".deviceStatus");
    status.textContent = output.muted ? output.status + " · Muda" : output.status;
    status.classList.toggle("live", !output.muted && (output.status === "Reproduzindo" || output.status === "Conectada"));
    const delay = card.querySelector(".delay");
    const volume = card.querySelector(".volume");
    const entry = card.querySelector(".delayEntry");
    if (!delay.dataset.dragging) {
      delay.value = output.delayMs;
      card.querySelector(".delayValue").textContent = delayLabel(output.delayMs);
    }
    const shownDelay = delayNumber.format(output.delayMs);
    if (!entry.dataset.edited && entry.value !== shownDelay) entry.value = shownDelay;
    if (!volume.dataset.dragging) {
      volume.value = output.volume;
      card.querySelector(".volumeValue").textContent = output.volume + "%";
    }
    const mute = card.querySelector(".mute");
    mute.textContent = output.muted ? "Ativar som" : "Mutar";
    mute.setAttribute("aria-label", mute.textContent + " em " + output.name);
    mute.setAttribute("aria-pressed", String(output.muted));
    card.querySelector(".remove").hidden = !panel;
    card.querySelector("meter").value = output.muted ? 0 : output.level;
    card.querySelector(".delayPanel").disabled = state.mode !== "together";
  }
  options("profiles", state.profiles.map(name => ({ label: name, value: name })), "Escolha um perfil");
  byId("profiles").disabled = state.profiles.length === 0;
}

byId("pairForm").onsubmit = async event => {
  event.preventDefault();
  const button = event.currentTarget.querySelector("button");
  button.disabled = true;
  try {
    const response = await request("/pair", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ session: sid, token, pin: byId("pin").value, name: byId("phone").value })
    });
    if (!response.ok) throw new Error(response.data?.error || "Falha ao parear. Gere um novo QR.");
    byId("pin").value = "";
    byId("pairError").textContent = "";
    byId("pairUi").hidden = true;
    history.replaceState(null, "", location.pathname);
    connection("Conectando", false);
    watch();
  } catch (error) {
    byId("pairError").textContent = error.name === "AbortError" || error instanceof TypeError
      ? "O notebook não respondeu. Confira o Wi-Fi e o QR." : error.message;
  } finally {
    button.disabled = false;
  }
};

for (const [id, action] of Object.entries({
  start: "start", stop: "stop", legacyStop: "stop", calibrate: "calibrate", finish: "finishCalibration",
  click: "click", selectPair: "selectPair", refresh: "refreshDevices"
})) byId(id).onclick = () => send(action);
for (const [id, action] of [["mode", "setMode"], ["inputMode", "setInputMode"], ["source", "setSource"]]) {
  byId(id).onchange = event => {
    const value = event.target.value;
    event.target.blur();
    if (value) send(action, id === "source" ? { id: value } : { name: value });
  };
}
byId("candidates").onchange = () => byId("addOutput").disabled = !byId("candidates").value;
byId("addOutput").onclick = () => {
  const id = byId("candidates").value;
  if (id) send("addOutput", { id });
};
byId("profiles").onchange = event => {
  if (event.target.value) send("loadProfile", { name: event.target.value });
  event.target.value = "";
};
byId("save").onclick = () => byId("profileDialog").showModal();
byId("cancelProfile").onclick = () => byId("profileDialog").close();
byId("profileForm").onsubmit = event => {
  event.preventDefault();
  send("saveProfile", { name: byId("profileName").value });
  byId("profileDialog").close();
};
window.addEventListener("pagehide", () => {
  suspended = true;
  live = false;
  clearTimeout(retry);
  clearTimeout(watchdog);
  socket?.close();
  httpQueue.length = 0;
});
window.addEventListener("pageshow", event => {
  if (event.persisted) {
    suspended = false;
    if (!ended && !location.hash) watch();
  }
});

if (hasInvite) showPair(true, "Digite o PIN de seis dígitos exibido no notebook.");
else watch();
