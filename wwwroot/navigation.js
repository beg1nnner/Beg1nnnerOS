// ---------- сворачиваемое меню ----------
// Узкое окно (или масштаб Windows 125–150 %) — меню само сворачивается до иконок; кнопка в шапке меню закрепляет выбор.
function navPref() { try { return localStorage.getItem("nav-mini"); } catch (e) { return null; } }
function applyNav() {
  const p = navPref();
  document.body.classList.toggle("nav-mini", p === "1" || (p === null && window.innerWidth < 1180));
}
function toggleNav() {
  const mini = !document.body.classList.contains("nav-mini");
  try { localStorage.setItem("nav-mini", mini ? "1" : "0"); } catch (e) {}
  applyNav();
}
window.addEventListener("resize", applyNav); applyNav();
document.querySelectorAll("nav button[data-p]").forEach(b => { const t = b.querySelector("span"); if (t && !b.title) b.title = t.textContent.trim(); });
// ---------- навигация ----------
document.querySelectorAll("nav button[data-p]").forEach(b => b.onclick = () => go(b.dataset.p, b.dataset.sub || (b.dataset.p === "chat" ? "cmds" : "")));
const CRUMBS = {live:"Панель управления", music:"Эфир", chat:"Эфир", alerts:"Эфир", events:"Интерактив", votes:"Интерактив", captions:"Интерактив", settings:"Система", pro:"Система"};
function navMark() {
  const sec = document.querySelector("main > section:not(.hidden)"); if (!sec) return;
  const p = sec.id.slice(2);
  const modOn = p === "chat" && !document.querySelector('#p-chat [data-tab="mod"]').classList.contains("hidden");
  $("p-chat").classList.toggle("mod-mode", modOn);   // «Модерация» — отдельный пункт меню, вкладки «Чата» не показываем
  let cur = null;
  document.querySelectorAll("nav button[data-p]").forEach(x => { const on = x.dataset.p === p && (x.dataset.sub === "mod") === modOn; x.classList.toggle("on", on); if (on) cur = x; });
  $("tb-h").textContent = cur ? cur.querySelector("span").textContent : "";
  $("tb-crumb").textContent = modOn ? "Интерактив" : (CRUMBS[p] || "");
}
function go(p, sub) {
  document.querySelectorAll("main > section").forEach(s => s.classList.toggle("hidden", s.id !== "p-" + p));
  if (p === "music" && !sub && document.querySelector('#p-music .tabs .on')?.dataset.t === "player") loadFbNext();
  if (sub) { const g = document.querySelector(`#p-${p} .tabs button[data-t="${sub}"]`); if (g) g.click(); }
  if (p === "chat") { loadCommands(); loadTimers(); }
  if (p === "alerts") loadAlerts();
  if (p === "events") { renderEvents(); loadTools(); setTimeout(fitEvPrev, 30); }
  if (p === "settings") { loadBackups(); loadTools(); loadChangelog(); }
  if (p === "pro") loadPro();
  if (p === "votes") { vtOpen(); setTimeout(fitVtPrev, 30); }
  if (p === "captions") capOpen();
  navMark(); if (p === "live") loadLiveMetrics();
  try { history.replaceState(null, "", "#" + p); } catch (e) {}
}
document.querySelectorAll(".tabs[data-group]").forEach(tabs => tabs.querySelectorAll("button").forEach(b => b.onclick = () => {
  tabs.querySelectorAll("button").forEach(x => x.classList.toggle("on", x === b));
  tabs.parentElement.querySelectorAll(":scope > [data-tab]").forEach(d => d.classList.toggle("hidden", d.dataset.tab !== b.dataset.t));
  if (["mstats", "cstats"].includes(b.dataset.t)) loadStats();
  if (b.dataset.t === "health") { renderPins(); healthRefresh(); }
  if (b.dataset.t === "orders") cacheLoad();
  if (b.dataset.t === "overlay") fitOverlay();
  if (b.dataset.t === "vtimers") loadTimers();
  if (b.dataset.t === "tools") loadTools();
  if (b.dataset.t === "obschat") renderChatThemes(true);
  if (b.dataset.t === "sstats") loadStreams();
  if (b.dataset.t === "mhist") loadHistory();
  if (b.dataset.t === "player") loadFbNext();
  if (b.dataset.t === "mod") { loadMod(); modActs(); }
  if (["themes", "give", "prof"].includes(b.dataset.t)) loadPro();
  if (b.dataset.t === "wheel") wlOpen();
  navMark();
}));
