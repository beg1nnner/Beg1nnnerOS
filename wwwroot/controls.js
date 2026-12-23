// ---------- свёрнутые пояснения ----------
// Длинные пояснения под настройками прячутся под «Подробнее» — пользователь раскрывает их сам.
const HINT_IC = '<svg class="ic" aria-hidden="true" width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round"><circle cx="12" cy="12" r="9"/><path d="M12 11v6M12 7h.01"/></svg>';
function hintify(root) {
  (root || document).querySelectorAll("main > section .muted.small, main > section .small.muted, main > section p.small, main > section div.muted").forEach(el => {
    if (el.classList.contains("hint") || el.id || el.querySelector("[id], input, select, textarea, button")) return;
    if (el.closest("details, table, .log, .chips, .metrics, .np, .qa, .mod-it, .evl, .cl, .tm-mini, .std, nav, .topbar, .hint, .al-card, [id='live-q']")) return;
    const txt = el.textContent.replace(/\s+/g, " ").trim();
    if (txt.length < 100) return;
    const b = document.createElement("button");
    b.type = "button"; b.className = "hint-t"; b.setAttribute("aria-expanded", "false");
    const lbl = () => (window.tr || (x => x))(el.classList.contains("open") ? "Скрыть" : "Подробнее");
    b.innerHTML = HINT_IC + `<span data-noi18n>${lbl()}</span>`;
    b.onclick = () => { el.classList.toggle("open"); b.setAttribute("aria-expanded", el.classList.contains("open")); b.querySelector("span").textContent = lbl(); };
    el.classList.add("hint"); el.before(b);
  });
}
hintify();
// ---------- мгновенные обновления (WebSocket) ----------
// Программа сама присылает состояние, как только что-то изменилось; если соединения нет — панель опрашивает её как раньше.
let WS_OK=false, WS_RETRY=1000, panelSocket=null, socketRetry=null, socketStarted=false;
function closePanelSocket(){
  clearTimeout(socketRetry);
  WS_OK=false;
  const old=panelSocket; panelSocket=null;
  old?.close();
}
function reconnectPanel(){closePanelSocket(); if(socketStarted)wsState();}
function wsState(){
  socketStarted=true;
  if(panelSocket||panelAsleep()||!S)return;
  let ws, snapshot;
  const mode=S.ui.performance||"standard";
  try{ ws=panelSocket=new WebSocket((location.protocol==="https:"?"wss://":"ws://")+location.host+"/ws/state?delta=1&mode="+encodeURIComponent(mode)); }
  catch{socketRetry=setTimeout(wsState,5000);return;}
  ws.onopen=()=>{if(panelSocket===ws){WS_OK=true;WS_RETRY=1000;}};
  ws.onmessage=e=>{
    if(ws!==panelSocket)return;
    try{
      const j=JSON.parse(e.data);
      if(j.data)snapshot=j.data;
      else if(j.patch&&snapshot) mergeState(snapshot,j.patch);
      else return;
      if(DEMO.on)poll();else poll(snapshot);
    }catch{ws.close();}
  };
  ws.onclose=()=>{
    if(ws!==panelSocket)return;
    panelSocket=null;WS_OK=false;
    socketRetry=setTimeout(wsState,WS_RETRY+Math.random()*350);
    WS_RETRY=Math.min(15000,WS_RETRY*2);
  };
  ws.onerror=()=>ws.close();
}
// ---------- плавные числа ----------
const COUNT_PREV = {};
function countUp(root) {
  root.querySelectorAll("b[data-count]").forEach((b, i) => {
    const key = root.id + i, to = +b.dataset.count, from = COUNT_PREV[key] ?? 0; COUNT_PREV[key] = to;
    if (lastMode==="eco" || from === to || !isFinite(to)) { b.textContent = to; return; }
    const t0 = performance.now(), d = 700;
    const step = t => { const k = Math.min(1, (t - t0) / d), e = 1 - Math.pow(1 - k, 3); b.textContent = Math.round(from + (to - from) * e); if (k < 1) requestAnimationFrame(step); };
    requestAnimationFrame(step);
  });
}
// ---------- пустые состояния ----------
function emptyBox(title, text, btn, onclick) {
  return `<div class="empty"><span class="empty-ic"><svg class="ic" aria-hidden="true" width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"><path d="M3 7h18M5 7l1 13h12l1-13M9 7V4h6v3"/></svg></span>
    <b>${title}</b>${text ? `<span>${text}</span>` : ""}${btn ? `<button class="sm primary" onclick="${onclick}">${btn}</button>` : ""}</div>`;
}
// ---------- нативные элементы: заполненная дорожка ползунка, образец цвета с hex ----------
function rangeFill(el) {
  const min = +el.min || 0, max = +el.max || 100, v = +el.value;
  el.style.setProperty("--p", ((v - min) / ((max - min) || 1) * 100) + "%");
}
function colorHex(el) {
  let h = el.nextElementSibling;
  if (!h || !h.classList.contains("hex")) { h = document.createElement("span"); h.className = "hex"; h.setAttribute("aria-hidden", "true"); el.after(h); }
  h.textContent = (el.value || "").toUpperCase();
}
function decorateInputs(root) {
  (root || document).querySelectorAll('input[type=range]').forEach(rangeFill);
  (root || document).querySelectorAll('input[type=color]:not(.no-hex)').forEach(colorHex);
}
document.addEventListener("input", e => {
  if (e.target.matches?.("input[type=range]")) rangeFill(e.target);
  else if (e.target.matches?.("input[type=color]:not(.no-hex)")) colorHex(e.target);
}, true);
// значения часто ставит скрипт (опрос состояния, загрузка настроек) — подравниваем после каждой отрисовки
new MutationObserver(() => { clearTimeout(window.DECO_T); window.DECO_T = setTimeout(() => decorateInputs(), 80); }).observe(document.body, {childList: true, subtree: true});
setInterval(() => {if(!panelAsleep())document.querySelectorAll("section:not(.hidden) input[type=range]").forEach(el=>{if(el.offsetParent)rangeFill(el)})}, 1500);
// ---------- скелетоны → состояние ошибки ----------
// Пока данных нет — «скелет». Упала загрузка — сразу «Не удалось загрузить» + «Повторить» (а не всплывающее сообщение).
// Сторож через 8 секунд — запасной вариант для списков, которые приходят из общего состояния.
const SKEL_LOAD = {"fb-next": () => loadFbNext(), "c-custom": () => loadCommands(), "c-std": () => loadCommands(), "c-timers-mini": () => loadTimers(), "c-timers": () => loadTimers(),
  "mod-list": () => loadMod(true), "ur-list": () => loadUnbanReq(true), "sus-list": () => loadSuspicious(), "al-list": () => loadAlerts(), "ss-total": () => loadStreams(), "ss-list": () => loadStreams(), "log": () => loadLog(), "mh-list": () => loadHistory(),
  "ms-body": () => loadStats(), "ev-list": () => loadSettings(), "th-list": () => loadSettings(), "m-queue": () => poll(), "gv-entries": () => loadGiveaway()};
const SKEL_HTML = '<div class="skel"></div><div class="skel"></div><div class="skel"></div>';
const skelFill = el => el.tagName === "TBODY" ? `<tr class="skel-tr"><td colspan="12">${SKEL_HTML}</td></tr>` : SKEL_HTML;
function skelError(id) {
  const el = $(id); if (!el || !el.querySelector(".skel")) return;
  const box = `<div class="load-err" role="alert"><span class="empty-ic">${ICON.alert}</span><b>${tr("Не удалось загрузить")}</b>
    <span>${tr("Программа не ответила. Проверьте, что Beg1nnnerOS запущена, и попробуйте ещё раз.")}</span>
    <button class="sm" onclick="skelRetry('${id}')">${tr("Повторить")}</button></div>`;
  el.innerHTML = el.tagName === "TBODY" ? `<tr class="err-tr"><td colspan="12">${box}</td></tr>` : box;
}
function skelRetry(id) {
  const el = $(id); if (!el) return;
  el.innerHTML = skelFill(el); el.dataset.skelSince = Date.now();
  Promise.resolve().then(SKEL_LOAD[id]).catch(() => skelError(id));
}
// загрузчик упал — все его «скелеты» сразу превращаются в ошибку
function skelGuard(name, ids) {
  const fn = window[name]; if (typeof fn !== "function") return;
  window[name] = function (...a) { return Promise.resolve().then(() => fn.apply(this, a)).catch(e => { ids.forEach(skelError); throw e; }); };
}
document.querySelectorAll("[data-skel]").forEach(el => el.innerHTML = skelFill(el));
document.querySelectorAll(".inp-u input:not([placeholder])").forEach(el => el.placeholder = "—");
function skelWatch() {
  Object.keys(SKEL_LOAD).forEach(id => {
    const el = $(id); if (!el) return;
    if (!el.offsetParent || !el.querySelector(".skel")) { delete el.dataset.skelSince; return; }
    const since = +el.dataset.skelSince || (el.dataset.skelSince = Date.now());
    if (Date.now() - since > 8000) { delete el.dataset.skelSince; skelError(id); }
  });
}
setInterval(()=>{if(!panelAsleep())skelWatch()},2000);
// ---------- подсказки по интерфейсу (тур) ----------
const TOUR = [
  {sel: "nav", title: "Все разделы — здесь", text: "Эфир, музыка, чат, алерты, события и настройки. Кнопкой вверху меню его можно свернуть до иконок."},
  {sel: ".np", title: "Сейчас играет и очередь", text: "Пауза, пропуск, лайк трека и громкость. Ниже — очередь заказов зрителей с тем, кто заказал.", page: "live"},
  {sel: ".tb-search", title: "Поиск по программе", text: "Найдите любую настройку по слову — например, «перевод» или «громкость». Быстро: Ctrl+K."},
  {sel: "#tb-bell", title: "Уведомления", text: "Здесь сохраняются все всплывающие сообщения и ошибки — ничего не потеряется во время стрима."},
  {sel: "#tb-health", title: "Состояние подключений", text: "Зелёное — всё работает. Если что-то отвалится, здесь станет жёлтым, а в «Эфире» появится кнопка «Исправить»."},
];
let TOUR_I = -1;
function startTour(force) {
  try { if (!force && localStorage.getItem("tour-done")) return; } catch (e) {}
  go("live"); TOUR_I = 0;
  let o = $("tour"); if (!o) { o = document.createElement("div"); o.id = "tour"; o.innerHTML = '<div class="tour-hole"></div><div class="tour-card" role="dialog" aria-live="polite"></div>'; document.body.appendChild(o); }
  o.classList.remove("hidden"); tourShow();
}
function tourEnd() { const o = $("tour"); if (o) o.classList.add("hidden"); TOUR_I = -1; try { localStorage.setItem("tour-done", "1"); } catch (e) {} }
function tourShow() {
  const st = TOUR[TOUR_I]; if (!st) return tourEnd();
  if (st.page) go(st.page);
  const el = document.querySelector(st.sel); if (!el) { TOUR_I++; return tourShow(); }
  const T = window.tr || (x => x);
  el.scrollIntoView({block: "nearest"});
  const r = el.getBoundingClientRect(), pad = 8, o = $("tour"), hole = o.querySelector(".tour-hole"), card = o.querySelector(".tour-card");
  Object.assign(hole.style, {left: (r.left - pad) + "px", top: (r.top - pad) + "px", width: (r.width + pad * 2) + "px", height: Math.min(r.height + pad * 2, innerHeight - 20) + "px"});
  card.innerHTML = `<div class="micro">${TOUR_I + 1} / ${TOUR.length}</div><b>${T(st.title)}</b><span>${T(st.text)}</span>
    <div class="tour-a"><button class="sm" onclick="tourEnd()">${T("Пропустить")}</button><span class="grow"></span>
    ${TOUR_I ? `<button class="sm" onclick="TOUR_I--;tourShow()">${T("Назад")}</button>` : ""}<button class="sm primary" onclick="TOUR_I++;tourShow()">${T(TOUR_I === TOUR.length - 1 ? "Готово" : "Далее")}</button></div>`;
  const cw = 340, below = r.bottom + 16 + 190 < innerHeight;
  let left = Math.min(innerWidth - cw - 16, Math.max(16, r.left + (r.width > cw ? 0 : r.width / 2 - cw / 2)));
  if (r.width > innerWidth * .5 && r.height > innerHeight * .5) left = Math.max(16, r.right - cw - 24);
  if (r.left < 300 && r.height > innerHeight * .6) { left = r.right + 18; }
  card.style.left = left + "px";
  card.style.top = (r.height > innerHeight * .6 ? Math.max(16, r.top + 40) : below ? r.bottom + 16 : Math.max(16, r.top - 16 - card.offsetHeight)) + "px";
}
window.addEventListener("resize", () => { if (TOUR_I >= 0) tourShow(); });
document.addEventListener("keydown", e => { if (TOUR_I >= 0 && e.key === "Escape") tourEnd(); });
// ---------- что нового ----------
let CHL_DONE = false;
async function loadChangelog() {
  if (CHL_DONE) return;
  let r; try { r = await api("/changelog"); } catch (e) { return; }
  CHL_DONE = true;
  const list = items => `<ul>${items.map(x => `<li>${esc(x)}</li>`).join("")}</ul>`;
  $("chl").innerHTML = (r.items || []).slice(0, 4).map(v => {
    const more = v.items.length > 4
      ? `<details><summary>Ещё изменения (${v.items.length - 4})</summary>${list(v.items.slice(4))}</details>` : "";
    const note = v.note ? `<p class="chl-note">${ICON.heart || ""}<span>${esc(v.note)}</span></p>` : "";
    return `<div class="chl-v"><span class="pill">${esc(v.version)}</span><div class="chl-body">${note}${list(v.items.slice(0, 4))}${more}</div></div>`;
  }).join("")
    || '<span class="muted small">История изменений недоступна</span>';
}
// ---------- сегмент-переключатели ----------
function segify() {
  document.querySelectorAll("select[data-seg]:not(.seg-src)").forEach(sel => {
    sel.classList.add("seg-src");
    const box = document.createElement("div"); box.className = "seg"; box.setAttribute("role", "radiogroup");
    sel.after(box); sel._seg = box;
  });
  segSync();
}
function segSync() {
  document.querySelectorAll("select.seg-src").forEach(sel => {
    const box = sel._seg; if (!box) return;
    const sig = [...sel.options].map(o => o.value + "=" + o.textContent).join("|");
    if (box._sig !== sig) {
      box._sig = sig;
      box.innerHTML = [...sel.options].map(o => `<button type="button" role="radio" data-v="${esc(o.value)}">${esc(o.textContent)}</button>`).join("");
      box.querySelectorAll("button").forEach(b => b.onclick = () => {
        sel.value = b.dataset.v; sel.dispatchEvent(new Event("input", {bubbles: true})); sel.dispatchEvent(new Event("change", {bubbles: true})); segSync();
      });
    }
    box.querySelectorAll("button").forEach(b => { const on = b.dataset.v === sel.value; b.classList.toggle("on", on); b.setAttribute("aria-checked", on); });
    box.classList.toggle("dis", sel.disabled);
  });
}
document.addEventListener("change", e => { if (e.target.matches && e.target.matches("select.seg-src")) segSync(); });
segify(); setInterval(()=>{if(!panelAsleep())segSync()},1500);
// ---------- поиск Ctrl K ----------
let CK_ITEMS = [], CK_SEL = 0;
function ckIndex() {
  const out = [];
  document.querySelectorAll("nav button[data-p]").forEach(b => out.push({t: b.querySelector("span").textContent, where: "Раздел", p: b.dataset.p, sub: b.dataset.sub || ""}));
  document.querySelectorAll("main > section").forEach(sec => {
    const p = sec.id.slice(2), pn = (document.querySelector(`nav button[data-p="${p}"]:not([data-sub])`) || {}).textContent || "";
    sec.querySelectorAll(".tabs[data-group] > button").forEach(b => { if (!b.classList.contains("hidden") || b.dataset.t === "mod") out.push({t: b.textContent.trim(), where: pn.trim(), p, sub: b.dataset.t}); });
    sec.querySelectorAll("h3").forEach(h => {
      const tab = h.closest("[data-tab]"), txt = h.textContent.trim(); if (!txt || txt.length > 70) return;
      const tb = tab ? sec.querySelector(`.tabs button[data-t="${tab.dataset.tab}"]`) : null;
      out.push({t: txt, where: pn.trim() + (tb ? " → " + tb.textContent.trim() : ""), p, sub: tab ? tab.dataset.tab : "", el: h});
    });
  });
  out.push(...settingEntries());
  // действия (не разделы): выполняются сразу
  out.push({t: tr(DEMO.on ? "Выйти из примера" : "Показать на примере"), where: tr("Действие"), run: () => DEMO.on ? demoStop() : demoStart()});
  out.push({t: tr("Поблагодарить разработчика"), where: tr("Ссылка"), run: openSupport});
  out.push({t: tr(SAFE ? "Выключить «Безопасно для стрима»" : "Безопасно для стрима: скрыть ключи и адреса"), where: tr("Действие"), run: () => safeSet(!SAFE, true)});
  const seen = new Set();
  return out.filter(x => { const k = x.t + "|" + x.where; if (seen.has(k)) return false; seen.add(k); return true; });
}
function openCmdk() { $("cmdk").classList.remove("hidden"); $("ck-q").value = ""; ckRender(); setTimeout(() => $("ck-q").focus(), 10); }
function closeCmdk() { $("cmdk").classList.add("hidden"); }
function ckRender() {
  const q = $("ck-q").value.trim().toLowerCase();
  const all = ckIndex();
  CK_ITEMS = (q ? all.filter(x => (x.t + " " + x.where).toLowerCase().includes(q)) : all.filter(x => x.where === "Раздел" || !x.el)).slice(0, 40);
  CK_SEL = Math.min(CK_SEL, Math.max(0, CK_ITEMS.length - 1));
  $("ck-list").innerHTML = CK_ITEMS.map((x, i) => `<button class="ck-it ${i === CK_SEL ? "sel" : ""}" onclick="ckGo(${i})"><b>${esc(x.t)}</b><small>${esc(x.where)}</small></button>`).join("")
    || '<div class="muted small u-p-4">Ничего не нашлось</div>';
}
function ckGo(i) {
  const x = CK_ITEMS[i]; if (!x) return;
  if (x.run) { closeCmdk(); x.run(); return; }
  closeCmdk(); go(x.p, x.sub);
  if (x.el) setTimeout(() => { const c = x.el.closest(".card") || x.el; c.scrollIntoView({block: "center", behavior: "smooth"}); c.classList.remove("flash"); void c.offsetWidth; c.classList.add("flash"); if(x.el.dataset.s) x.el.focus({preventScroll:true}); }, 80);
}
$("ck-q").oninput = () => { CK_SEL = 0; ckRender(); };
$("ck-q").onkeydown = e => {
  if (e.key === "ArrowDown") { CK_SEL = Math.min(CK_ITEMS.length - 1, CK_SEL + 1); ckRender(); e.preventDefault(); }
  else if (e.key === "ArrowUp") { CK_SEL = Math.max(0, CK_SEL - 1); ckRender(); e.preventDefault(); }
  else if (e.key === "Enter") ckGo(CK_SEL);
  else if (e.key === "Escape") closeCmdk();
};
document.addEventListener("keydown", e => {
  if ((e.ctrlKey || e.metaKey) && (e.key === "k" || e.key === "K" || e.code === "KeyK")) { e.preventDefault(); openCmdk(); }
  else if (e.key === "Escape" && !$("cmdk").classList.contains("hidden")) closeCmdk();
});
// ---------- показатели эфира ----------
async function loadLiveMetrics() {
  if ($("p-live").classList.contains("hidden")) return;
  let st; try { st = await api("/stats?period=stream"); } catch (e) { return; }
  const m = st.music || {}, c = st.chat || {};
  $("live-metrics").innerHTML = [["Заказов за стрим", m.orders, m.rejected ? `отклонено: ${m.rejected}` : "музыка за баллы"], ["Потрачено баллов", m.points, "на музыку"],
    ["Сообщений в чате", c.messages, "за этот стрим"], ["Зрителей в чате", c.users, "писали хотя бы раз"]]
    .map(([t, v, n]) => `<div><span class="micro">${t}</span><b data-count="${v ?? 0}">${v ?? 0}</b><small>${n}</small></div>`).join("");
  countUp($("live-metrics"));
}
function lastDays() { const n = ["вс", "пн", "вт", "ср", "чт", "пт", "сб"]; return [...Array(7)].map((_, i) => n[new Date(Date.now() - (6 - i) * 864e5).getDay()]); }
function vbars(vals, labels) {
  const max = Math.max(1, ...vals), top = vals.indexOf(Math.max(...vals));
  return `<div class="vb">${vals.map((v, i) => `<div class="vb-c" title="${labels[i]}: ${v}"><span class="vb-v">${v || ""}</span><i style="height:${Math.max(2, Math.round(v / max * 150))}px" class="${i === top && v ? "top" : ""}"></i><span class="vb-l">${labels[i]}</span></div>`).join("")}</div>`;
}
function wordCloud(words) {
  if (!words || !words.length) return '<span class="muted small">Пока пусто — слова появятся, когда в чате начнут писать</span>';
  const max = Math.max(...words.map(w => w[1]));
  return `<div class="wcloud" data-noi18n>${words.map(([w, n]) => { const k = n / max; return `<span style="font-size:${12 + Math.round(k * 10)}px;padding:${4 + Math.round(k * 4)}px ${10 + Math.round(k * 6)}px">${esc(w)}<small>${n}</small></span>`; }).join("")}</div>`;
}
async function loadFbNext() {
  if (!$("fb-next")) return;
  if (loadFbNext.pending) return loadFbNext.pending;
  if (typeof ST !== "undefined" && ST?.music) loadFbNext.version = ST.music.fallback_version;
  loadFbNext.pending = fetchFbNext().finally(() => {
    loadFbNext.pending = null;
    if (loadFbNext.dirty) { loadFbNext.dirty = false; loadFbNext(); }
  });
  return loadFbNext.pending;
}
async function fetchFbNext() {
  let r; try { r = await api("/music/fallback/next"); } catch (e) { $("fb-next").innerHTML = SKEL_HTML; skelError("fb-next"); return; }
  if (loadFbNext.dirty) return;
  $("fb-next-st").textContent = r.status || "";
  $("fb-next").innerHTML = (r.items || []).map((t, i) => `<div class="qrow u-gtc-22px-40px-minmax-0-1fr-52px"><span class="n">${i + 1}</span>
    <span class="cv ${t.liked ? "is-liked" : ""}">${artImg(t) || ICO_MUSIC}</span><span class="tt"><span data-noi18n>${esc(t.title)}</span>${t.liked ? `<span class="liked-mark" title="${tr("В избранном")}">${ICON.heartFill}</span>` : ""}</span><span class="d">${fmt(t.duration)}</span></div>`).join("")
    || '<span class="muted small">Резервный плейлист выключен или пуст</span>';
}
function setHTML(el, html) { if (typeof el === "string") el = $(el); if (el && el._h !== html) { el._h = html; el.innerHTML = html; } }
function hbars(rows, unit, people=false) {
  const max = Math.max(1, ...rows.map(r => r[1]));
  return rows.map(([t, v]) => `<div class="hb"><div class="t"><span data-noi18n>${people ? CreatorName.html(t) : esc(t)}</span><span>${v}${unit ? " " + unit : ""}</span></div><div class="b"><i style="width:${Math.round(v / max * 100)}%"></i></div></div>`).join("")
    || '<span class="muted small">Пока пусто</span>';
}
async function loadStats() {
  const ms = await api("/stats?period=" + $("ms-period").value);
  const m = ms.music;
  $("ms-body").innerHTML = `<div class="metrics u-sh-none u-bg-field">${[["Заказов", m.orders], ["Отказов", m.rejected], ["Пропусков", m.skips], ["Потрачено баллов", m.points]]
    .map(([t, v]) => `<div><span class="micro">${t}</span><b>${v}</b></div>`).join("")}</div>
    <div class="st-cols"><div><h3>Топ композиций</h3>${hbars(m.top_tracks, "")}</div><div><h3>Топ зрителей</h3>${hbars(m.top_users, "",true)}</div></div>
    ${m.by_day ? `<h3 class="u-mt-6">Заказы по дням</h3>${vbars(m.by_day, lastDays())}` : ""}
    <div class="small muted u-mt-4">${tr("Среднее время до начала трека за стрим")}: ${window.MUS_AVG ? `<b>${String(window.MUS_AVG.sec).replace(".", ",")} ${tr("с")}</b> (${tr("заказов в пустую очередь")}: ${window.MUS_AVG.count})` : tr("пока нет заказов в пустую очередь")}</div>`;
  const cs = (await api("/stats?period=" + $("cs-period").value)).chat;
  $("cs-body").innerHTML = `<div class="metrics u-sh-none u-bg-field"><div><span class="micro">Сообщений</span><b>${cs.messages}</b></div><div><span class="micro">Зрителей</span><b>${cs.users}</b></div></div>
    <div class="st-cols"><div><h3>Самые активные</h3>${hbars(cs.top, "сообщ.",true)}</div>
      <div><h3>Популярные команды</h3>${hbars((cs.details || {}).commands || [], "")}</div></div>
    ${cs.details ? `<h3 class="u-mt-6">Активность по часам</h3>${vbars(cs.details.hours, cs.details.hours.map((_, i) => String(i).padStart(2, "0")))}
      <h3 class="u-mt-6">Частые слова и смайлы</h3>${wordCloud(cs.details.words)}` : ""}`;
}

// ---------- модальные окна ----------
function modal(html) { $("modal-body").innerHTML = html; $("modal").classList.remove("hidden"); }
function closeModal() { $("modal").classList.add("hidden"); $("modal-body").innerHTML = ""; }
const accessOptions = v => Object.entries(ACCESS).map(([k, t]) => `<option value="${k}" ${k === v ? "selected" : ""}>${t}</option>`).join("");
const VARS = ["{user}", "{touser}", "{login}", "{args}", "{1}", "{channel}", "{uptime}", "{game}", "{title}", "{count}", "{random}"];
function varsHtml(list, target) {
  return `<div class="vars small muted u-mt-2">Подстановки: ${list.map(v => `<code onclick="insertVar('${target}','${v}')">${v}</code>`).join("")}</div>`;
}
function insertVar(id, v) {
  const el = $(id); const s = el.selectionStart ?? el.value.length;
  el.value = el.value.slice(0, s) + v + el.value.slice(el.selectionEnd ?? s); el.focus();
}

// ---------- Команды ----------
let CMDS = {custom:[], standard:{}};
// «Заблокировать» в «Эфире»: трек, его исполнителя или канал YouTube
// обложки треков; адреса, которые не загрузились, запоминаем и больше не показываем
const ART_BAD = new Set();
const artImg = t => t && t.cover && !ART_BAD.has(t.cover) ? `<img src="/api/cover?u=${encodeURIComponent(t.cover)}" data-cover="${esc(t.cover)}" alt="" loading="lazy" onerror="ART_BAD.add(this.dataset.cover);this.remove()">` : "";
document.addEventListener("DOMContentLoaded", () => { const a = $("np-art"); if (a) a.onerror = () => { ART_BAD.add(a.dataset.src); a.hidden = true; }; });
// ---------- «Безопасно для стрима» ----------
// Помеченное data-secret размыто (поля — точками), в тостах, уведомлениях и журнале ключи/адреса/пути заменяются.
// Кнопки «Скопировать» по-прежнему копируют настоящее значение — маскируется только показ.
let SAFE = false;
try { SAFE = localStorage.getItem("b1-safe") === "1"; } catch (e) {}
document.documentElement.classList.toggle("safe", SAFE);
const SAFE_RULES = [
  [/\b(?:https?|wss?):\/\/[^\s"'<>«»()]+/gi, "[ссылка скрыта]"],
  [/[\w.+-]+@[\w-]+(?:\.[\w-]+)+/g, "[почта скрыта]"],
  [/\b\d{6,12}:[\w-]{25,}\b/g, "••••••"],                       // токен Telegram
  [/\b(?:oauth:)?[A-Za-z0-9_-]{26,}\b/g, "••••••"],               // ключи и токены
  [/\b(?:\d{1,3}\.){3}\d{1,3}(?::\d+)?\b/g, "•.•.•.•"],         // IP-адреса
  [/([A-Za-z]:\\(?:Users|Пользователи)\\)[^\\\s"'«»]+/gi, "$1•••"],  // пути с именем пользователя
  [/(\/(?:home|Users)\/)[^\/\s"'«»]+/g, "$1•••"],
];
function safeMask(t) {
  t = String(t ?? "");
  return SAFE ? SAFE_RULES.reduce((a, [re, to]) => a.replace(re, to), t) : t;
}
function safeInputs() {
  document.querySelectorAll("input[data-secret]").forEach(el => {
    if (SAFE) { if (el.type !== "password") { el.dataset.otype = el.type; el.type = "password"; } }
    else if (el.dataset.otype) { el.type = el.dataset.otype; delete el.dataset.otype; }
  });
}
function safeSet(on, save) {
  SAFE = !!on;
  document.documentElement.classList.toggle("safe", SAFE);
  try { localStorage.setItem("b1-safe", SAFE ? "1" : "0"); } catch (e) {}
  $("tb-safe").setAttribute("aria-pressed", SAFE); $("tb-safe-b").hidden = !SAFE;
  safeInputs(); renderNotifs();
  if ($("log")) loadLog().catch(() => {});
  if (save) {
    if (S && S.ui) S.ui.stream_safe = SAFE;
    if (DEMO.on) { clearTimeout(SAVE_T); SAVE_T = null; }
    else queueSave($("tb-safe"), 100);
    toast(SAFE ? "Безопасно для стрима: ключи, адреса и пути скрыты" : "Режим «Безопасно для стрима» выключен");
  }
}
// новые поля в модалках и перерисованных блоках тоже переключаем в «пароль»
document.addEventListener("DOMContentLoaded", () => { $("tb-safe").setAttribute("aria-pressed", SAFE); $("tb-safe-b").hidden = !SAFE; safeInputs(); });
new MutationObserver(() => { if (SAFE) safeInputs(); }).observe(document.documentElement, {childList: true, subtree: true});
