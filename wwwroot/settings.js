// ---------- настройки (data-s) ----------
async function loadSettings(keepFocus) {
  const revision = editVersion;
  const j = await api("/settings");
  if (keepFocus && revision !== editVersion) return;
  for (const k of ["music","alerts"]) if (volumeWrites[k] && S) j.data[k].volume = S[k].volume;
  if(typeof openHistory==="function") openHistory(j.historyProfile||"");
  BASE = structuredClone(j.data);
  S = j.data; ACCESS = j.access; META.events = j.event_types;
  if (!!(S.ui && S.ui.stream_safe) !== SAFE) safeSet(S.ui && S.ui.stream_safe);
  $("dev").innerHTML = '<option value="">Системное по умолчанию</option>' + j.devices.map(d => `<option value="${d.id}">${esc(d.name)}</option>`).join("");
  document.querySelectorAll("[data-s]").forEach(el => {
    if (keepFocus && el === document.activeElement) return;   // не сбиваем то, что пользователь сейчас печатает
    const v = getPath(S, el.dataset.s);
    if (el.type === "checkbox") el.checked = !!v;
    else if (el.hasAttribute("data-list")) el.value = (v || []).join("\n");
    else el.value = v ?? "";
  });
  if (!LAY_GRAB && !document.querySelector(".lay-drag")) layApply();
  spGate();
  if ($("xf-v")) { const v = +getPath(S, "music.crossfade") || 0; $("xf-v").textContent = v > 0 ? v + " сек" : "выключен"; }
  $("secret").placeholder = S.twitch.has_secret ? "•••••• сохранён (пусто — оставить прежний)" : "";
  document.querySelectorAll("[data-has]").forEach(el => el.placeholder = getPath(S, el.dataset.has) ? "•••••• сохранён (пусто — оставить прежний)" : "не указан");
  META.hotkeys = j.hotkey_actions;
  $("hk-list").innerHTML = Object.entries(j.hotkey_actions).map(([k, t]) => `<tr><td>${t}</td>
    <td class="u-w-220px"><input data-s="hotkeys.${k}" value="${esc(S.hotkeys[k])}"></td><td class="small" id="hk-${k}"></td></tr>`).join("");
  applyPerformance();
  applyUiTheme(S.ui.theme || "studio"); fillHotkeyHints(); renderUiThemes(); renderChatThemes(true); renderOut();
  if (window.i18nInputs) window.i18nInputs();
  renderEvents(); fitOverlay(); segSync();
  accState("acc-ya", !!(S.yandex && S.yandex.has_token));
}
function accState(id, on, nick) {
  const box = $(id); if (!box) return;
  box.classList.toggle("is-on", !!on);
  box.closest(".card").querySelectorAll(".acc-help").forEach(d => d.classList.toggle("hidden", !!on));
  const av = box.querySelector(".acc-av:not(.ya):not(.da)"); if (av) av.textContent = nick ? nick[0] : "?";
  const nk = box.querySelector(".acc-who > b[id]"); if (nk) nk.innerHTML = CreatorName.html(nick);
}
function collect() {
  const out = JSON.parse(JSON.stringify(S));
  document.querySelectorAll("[data-s]").forEach(el => {
    let v;
    if (el.tagName === "SELECT" && !el.options.length) return;   // список ещё не загружен — не трогаем значение
    if (el.type === "checkbox") v = el.checked;
    else if (el.type === "number" || el.hasAttribute("data-num")) v = el.value === "" ? 0 : +el.value;
    else if (el.hasAttribute("data-list")) v = el.value.split("\n").map(x => x.trim()).filter(Boolean);
    else if (el.hasAttribute("data-bool")) v = el.value === "true";
    else v = el.value;
    setPath(out, el.dataset.s, v);
  });
  return out;
}
// Настройки сохраняются сами: после изменения — короткая пауза, затем сохранение и отметка «Сохранено» у карточки.
let SAVE_T = null, SAVE_EL = null, SAVING = null, BASE = null, editVersion = 0;
function cancelPanelSave() { clearTimeout(SAVE_T); SAVE_T = SAVE_EL = null; editVersion++; }
function changes(old, data) {
  const out = {};
  for (const [k,v] of Object.entries(data)) {
    if (JSON.stringify(old?.[k]) === JSON.stringify(v)) continue;
    out[k] = v && typeof v === "object" && !Array.isArray(v) ? changes(old?.[k],v) : v;
  }
  return out;
}
function queueSave(el, delay) {
  if (DEMO.on) return;
  editVersion++;
  if (el) SAVE_EL = el;
  clearTimeout(SAVE_T); SAVE_T = setTimeout(() => saveSettings(true), delay ?? 700);
}
async function flushSave() { if (SAVE_T) { clearTimeout(SAVE_T); SAVE_T = null; await saveSettings(true); } else if (SAVING) await SAVING; }
async function saveSettings(auto) {
  SAVE_T = null;
  if (DEMO.on || !S) return;
  if (SAVING) { const version = editVersion; await SAVING.catch(()=>{}); if (version === editVersion) return saveSettings(auto); return; }
  const revision = editVersion;
  const before = structuredClone(BASE || S);
  const langBefore = S && S.ui ? (S.ui.language || "ru") : "ru";
  const data = changes(before, collect()), el = SAVE_EL; SAVE_EL = null;
  let r;
  if (!Object.keys(data).length) return;
  if (typeof saveStatus==="function") saveStatus("Сохранение…");
  SAVING = api("/settings", data);
  try { r = await SAVING; if(typeof saveStatus==="function") saveStatus("Сохранено"); } catch (e) { if(typeof saveStatus==="function") saveStatus("Ошибка сохранения"); return; } finally { SAVING = null; }
  if (DEMO.on) return;
  if (revision !== editVersion) {
    // The following edit may revert the first one while its request is in flight.
    const merge = (dst,src) => Object.entries(src).forEach(([k,v]) => {
      if (v && typeof v === "object" && !Array.isArray(v)) merge(dst[k] ??= {},v);
      else dst[k] = v;
    });
    if (BASE) merge(BASE,data);
    return;
  }
  if (data.ui?.language && data.ui.language !== langBefore) { location.reload(); return; }
  if (r && r.restart_required) toast("Сохранено. Новый порт заработает после перезапуска.");
  else if (auto) savedMark(el, before); else toast("Сохранено");
  await loadSettings(true); poll();
  if (!$("p-settings").classList.contains("hidden") || !$("p-chat").classList.contains("hidden")) loadTools();
}
function savedMark(el, before) {
  const card = el && el.closest(".card, .mod-rule, .al-card");
  if (card) {
    let m = card.querySelector(":scope > .saved-mark");
    if (!m) { m = document.createElement("span"); m.className = "saved-mark"; card.appendChild(m); }
    m.innerHTML = '<svg class="ic" aria-hidden="true" width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="round" stroke-linejoin="round"><path d="M20 6L9 17l-5-5"/></svg>' + (window.tr || (x => x))("Сохранено") + `<button type="button" class="undo" onclick="undoSave()">${(window.tr || (x => x))("Отменить")}</button>`;
    m.classList.remove("show"); void m.offsetWidth; m.classList.add("show");
    clearTimeout(m._t); m._t = setTimeout(() => m.classList.remove("show"), 4000);
  }
  UNDO = changes(collect(), before);
  delete UNDO.music?.volume; delete UNDO.alerts?.volume;
  rememberRevision(UNDO);
}
let UNDO = null;
async function undoSave() {
  if (!UNDO) return;
  const prev = UNDO; UNDO = null;
  if(revisions[0]?.undo===prev){revisions.shift();renderHistory();}
  await api("/settings", prev); await loadSettings(); toast("Изменение отменено");
}
document.addEventListener("keydown", e => { if ((e.ctrlKey || e.metaKey) && e.code === "KeyZ" && UNDO && !e.target.closest("input, textarea, [contenteditable]")) { e.preventDefault(); undoSave(); } });
document.addEventListener("input", e => {
  const el = e.target.closest("[data-s]"); if (!el) return;
  const typing = el.matches("textarea, input:not([type=checkbox]):not([type=radio]):not([type=range]):not([type=color])");
  queueSave(el, typing ? 1200 : 500);
});
document.addEventListener("change", e => { const el = e.target.closest("[data-s]"); if (el) queueSave(el, 300); });
