// ---------- утилиты ----------
const $ = id => document.getElementById(id);
const HOSTED = !!(window.chrome && window.chrome.webview);   // открыто внутри программы (а не в браузере)
if (HOSTED) document.documentElement.classList.add("hosted");
const esc = s => String(s ?? "").replace(/[&<>"']/g, c => ({"&":"&amp;","<":"&lt;",">":"&gt;",'"':"&quot;","'":"&#39;"}[c]));

// ---------- линейные иконки (вместо эмодзи в интерфейсе): viewBox 24, обводка currentColor, скруглённые концы ----------
const svgIc = (d, size = 16, sw = 1.8) => `<svg class="ic" aria-hidden="true" width="${size}" height="${size}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="${sw}" stroke-linecap="round" stroke-linejoin="round">${d}</svg>`;
const ICON = {
  check: svgIc('<path d="M20 6L9 17l-5-5"/>'),
  x: svgIc('<path d="M18 6L6 18M6 6l12 12"/>', 14),
  mic: svgIc('<rect x="9" y="3" width="6" height="11" rx="3"/><path d="M5 11a7 7 0 0 0 14 0M12 18v3"/>', 18),
  refresh: svgIc('<path d="M21 12a9 9 0 1 1-3-6.7L21 8M21 3v5h-5"/>', 14),
  alert: svgIc('<path d="M10.3 3.9L1.8 18a2 2 0 001.7 3h17a2 2 0 001.7-3L13.7 3.9a2 2 0 00-3.4 0z"/><path d="M12 9v4M12 17h.01"/>'),
  info: svgIc('<circle cx="12" cy="12" r="9"/><path d="M12 16v-4M12 8h.01"/>'),
  trash: svgIc('<path d="M3 6h18M8 6V4h8v2M19 6l-1 14H6L5 6M10 11v6M14 11v6"/>', 15),
  edit: svgIc('<path d="M4 20h4L19 9l-4-4L4 16z"/>', 14),
  play: svgIc('<path d="M7 4.5v15l12-7.5z"/>', 14),
  stop: svgIc('<rect x="6" y="6" width="12" height="12" rx="2"/>', 14),
  lock: svgIc('<rect x="5" y="11" width="14" height="10" rx="2"/><path d="M8 11V7a4 4 0 018 0v4"/>', 14),
  trophy: svgIc('<path d="M8 21h8M12 17v4M7 4h10v5a5 5 0 01-10 0zM7 6H4a3 3 0 003 4M17 6h3a3 3 0 01-3 4"/>'),
  coin: svgIc('<circle cx="12" cy="12" r="8.5"/><path d="M12 7.5v9M9.5 10a2.5 2 0 015 0c0 2.5-5 1.5-5 4a2.5 2 0 005 0"/>'),
  gift: svgIc('<rect x="3" y="8" width="18" height="4" rx="1"/><path d="M5 12v9h14v-9M12 8v13M12 8S10.5 3 8 3.5 7 8 12 8zM12 8s1.5-5 4-4.5S17 8 12 8z"/>'),
  star: svgIc('<path d="M12 3l2.8 5.7 6.2.9-4.5 4.4 1.1 6.2L12 17.3 6.4 20.2l1.1-6.2L3 9.6l6.2-.9z"/>'),
  list: svgIc('<path d="M9 6h11M9 12h11M9 18h11M4 6h.01M4 12h.01M4 18h.01"/>'),
  heart: svgIc('<path d="M20.8 5.6a5.4 5.4 0 00-7.7 0L12 6.7l-1.1-1.1a5.4 5.4 0 10-7.7 7.7L12 22l8.8-8.7a5.4 5.4 0 000-7.7z"/>'),
  diamond: svgIc('<path d="M6 3h12l4 6-10 12L2 9z"/><path d="M2 9h20M12 21L8 9l4-6 4 6z"/>'),
  rocket: svgIc('<path d="M5 15c-1.5 1.3-2 5-2 5s3.7-.5 5-2c.7-.8.7-2.1-.1-2.9a2.2 2.2 0 00-2.9-.1z"/><path d="M12 15l-3-3a22 22 0 012-4A12.9 12.9 0 0122 2c0 2.7-.8 7.5-6 11a22.4 22.4 0 01-4 2z"/><path d="M9 12H4s.6-3 2-4c1.6-1.1 5 0 5 0M12 15v5s3-.6 4-2c1.1-1.6 0-5 0-5"/>'),
  film: svgIc('<rect x="3" y="3" width="18" height="18" rx="2"/><path d="M7 3v18M17 3v18M3 7.5h4M3 12h18M3 16.5h4M17 7.5h4M17 16.5h4"/>'),
  money: svgIc('<rect x="2" y="6" width="20" height="12" rx="2"/><circle cx="12" cy="12" r="2.5"/><path d="M6 12h.01M18 12h.01"/>'),
  party: svgIc('<path d="M5.8 11.3L2 22l10.7-3.8M4 3h.01M22 8h.01M15 2h.01M22 20h.01M22 2l-2.2.7a2.9 2.9 0 00-1.9 3.3c.2.9-.5 1.9-1.4 1.9h-.4L15 8M8.5 9.5l6 6c.5.5 0 1.6-1 1.6-2.8 0-7.1-4.3-7.1-7.1 0-1 1.1-1.5 1.6-1z"/>'),
  save: svgIc('<path d="M19 21H5a2 2 0 01-2-2V5a2 2 0 012-2h11l5 5v11a2 2 0 01-2 2z"/><path d="M17 21v-8H7v8M7 3v5h8"/>'),
  pulse: svgIc('<path d="M3 12h4l3-8 4 16 3-8h4"/>'),
  palette: svgIc('<circle cx="13.5" cy="6.5" r="1"/><circle cx="17.5" cy="10.5" r="1"/><circle cx="8.5" cy="7.5" r="1"/><circle cx="6.5" cy="12.5" r="1"/><path d="M12 2a10 10 0 000 20c1.1 0 2-.9 2-2 0-.5-.2-1-.5-1.3-.3-.4-.5-.8-.5-1.3 0-1.1.9-2 2-2h2.3A5.6 5.6 0 0022 10c0-4.4-4.5-8-10-8z"/>'),
  frame: svgIc('<rect x="3" y="3" width="18" height="18" rx="3"/><rect x="7" y="7" width="10" height="10" rx="1.5"/>'),
  type: svgIc('<path d="M4 7V4h16v3M9 20h6M12 4v16"/>'),
  music: svgIc('<path d="M9 18V5l12-2v13"/><circle cx="6" cy="18" r="3"/><circle cx="18" cy="16" r="3"/>'),
  chat: svgIc('<path d="M21 15a2 2 0 01-2 2H7l-4 4V5a2 2 0 012-2h14a2 2 0 012 2z"/>'),
  wave: svgIc('<path d="M18 11V6a2 2 0 00-4 0M14 10V4a2 2 0 00-4 0v2M10 10.5V6a2 2 0 00-4 0v8"/><path d="M18 8a2 2 0 014 0v6a8 8 0 01-8 8h-2c-2.8 0-4.5-.9-6-2.4l-3.6-3.6a2 2 0 012.8-2.8L7 15"/>'),
  youtube: svgIc('<rect x="2.5" y="5" width="19" height="14" rx="4"/><path d="M10 9.5v5l4.5-2.5z"/>'),
  yandex: svgIc('<circle cx="12" cy="12" r="9"/><path d="M13.5 17V7h-1.3C10.4 7 9.5 8.2 9.5 9.8c0 1.7.9 2.6 2.4 2.6h1.6M11.5 12.4L9 17"/>'),
  spotify: svgIc('<circle cx="12" cy="12" r="9"/><path d="M7.5 9.5c3-1 6.5-.7 9 .8M8 12.5c2.5-.7 5-.4 7 .7M8.5 15.3c2-.5 3.8-.3 5.3.5"/>'),
  hand: svgIc('<path d="M18 11V6a2 2 0 00-4 0v5M14 10V4a2 2 0 00-4 0v6M10 10.5V6a2 2 0 00-4 0v8"/><path d="M18 8a2 2 0 014 0v6a8 8 0 01-8 8h-2c-2.8 0-4.5-.9-6-2.4l-3.6-3.6a2 2 0 012.8-2.8L7 15"/>'),
  radio: svgIc('<circle cx="12" cy="12" r="2"/><path d="M16.2 7.8a6 6 0 010 8.5M7.8 16.2a6 6 0 010-8.5M19.1 4.9a10 10 0 010 14.2M4.9 19.1a10 10 0 010-14.2"/>'),
  minus: svgIc('<path d="M5 12h14"/>', 14),
  up: svgIc('<path d="M6 15l6-6 6 6"/>', 14),
  down: svgIc('<path d="M6 9l6 6 6-6"/>', 14),
  back: svgIc('<path d="M19 12H5M11 18l-6-6 6-6"/>', 15),
  next: svgIc('<path d="M5 12h14M13 6l6 6-6 6"/>', 15),
  key: svgIc('<circle cx="7.5" cy="15.5" r="4.5"/><path d="M10.7 12.3L20 3M16 7l3 3M14 9l2 2"/>'),
  clock: svgIc('<circle cx="12" cy="12" r="9"/><path d="M12 7v5l3 2"/>'),
  download: svgIc('<path d="M12 3v12M7 10l5 5 5-5M5 21h14"/>'),
  cloud: svgIc('<path d="M17.5 19H8a6 6 0 11.9-11.9A7 7 0 0119 9.5a4.8 4.8 0 01-1.5 9.5z"/>'),
  zap: svgIc('<path d="M13 2L4 14h7l-1 8 9-12h-7z"/>', 13),
  undo: svgIc('<path d="M9 14L4 9l5-5"/><path d="M4 9h10.5a5.5 5.5 0 010 11H11"/>', 14),
  spark: svgIc('<path d="M12 3l1.9 5.6L19.5 10l-5.6 1.9L12 17.5l-1.9-5.6L4.5 10l5.6-1.4z"/><path d="M19 15l.8 2.2L22 18l-2.2.8L19 21l-.8-2.2L16 18l2.2-.8z"/>'),
  speaker: svgIc('<path d="M11 5L6 9H2v6h4l5 4z"/><path d="M15.5 8.5a5 5 0 010 7M19 5a10 10 0 010 14"/>'),
  ext: svgIc('<path d="M7 17L17 7M8 7h9v9"/>', 13),
  heartFill: '<svg class="ic" aria-hidden="true" width="15" height="15" viewBox="0 0 24 24" fill="currentColor" stroke="currentColor" stroke-width="1.8" stroke-linejoin="round"><path d="M20.8 5.6a5.4 5.4 0 00-7.7 0L12 6.7l-1.1-1.1a5.4 5.4 0 10-7.7 7.7L12 22l8.8-8.7a5.4 5.4 0 000-7.7z"/></svg>',
  plus: svgIc('<path d="M12 5v14M5 12h14"/>', 14),
};
// подпись с иконкой: «иконка + текст» в одной строке
const icTx = (ic, text) => `<span class="ic-tx">${ICON[ic]}<span>${text}</span></span>`;
const fmt = s => { s = Math.max(0, Math.floor(s || 0)); const h = Math.floor(s/3600), m = Math.floor(s%3600/60), x = s%60;
  return (h ? h + ":" + String(m).padStart(2,"0") : m) + ":" + String(x).padStart(2,"0"); };
const base = () => location.origin.replace("localhost", "127.0.0.1");
let S = null, META = {}, ST = null, ACCESS = {};
let LAST_BTN = null, LAST_BTN_T = 0;
document.addEventListener("click", e => { const b = e.target.closest && e.target.closest("button"); if (b) { LAST_BTN = b; LAST_BTN_T = performance.now(); } }, true);
async function api(path, body, method) {
  // запрос из нажатия кнопки: показываем на ней индикатор загрузки, если ответ задерживается
  const clicked = LAST_BTN && performance.now() - LAST_BTN_T < 400 ? LAST_BTN : null;
  const btn = body !== undefined ? clicked : null;
  if (clicked) LAST_BTN = null;
  // фоновая загрузка (GET не по нажатию) ошибку во всплывающем окне не показывает — её видно в самой карточке
  const ctx = {quiet: !clicked && (body === undefined || /^\/(votes\/refresh|stats\/|log)/.test(path)), label: clicked ? (clicked.getAttribute("aria-label") || clicked.title || clicked.textContent || "").trim().replace(/\s+/g, " ") : ""};
  const bt = btn && setTimeout(() => { if (btn.isConnected) { btn.classList.add("busy"); btn.setAttribute("aria-busy", "true"); } }, 250);
  try { return await apiRaw(path, body, method, ctx); }
  finally { if (btn) { clearTimeout(bt); btn.classList.remove("busy"); btn.removeAttribute("aria-busy"); } }
}
async function apiRaw(path, body, method, ctx) {
  ctx = ctx || {};
  // демо-режим: ответы подменяются вымышленными, изменения не отправляются (см. demo.js)
  if (DEMO.on && !ctx.real) return demoApi(path, body, method, p => apiRaw(p, undefined, undefined, {quiet: true, real: true}));
  const opt = {method: method || (body === undefined ? "GET" : "POST"), headers:{}};
  if (body instanceof FormData) opt.body = body;
  else if (body !== undefined) { opt.headers["Content-Type"] = "application/json"; opt.body = JSON.stringify(body); }
  const retry = {label: "Повторить", run: () => api(path, body, method)};
  let r;
  try { r = await fetch("/api" + path, opt); }
  catch (e) { if (!ctx.quiet) toast(tr("Нет связи с программой — проверьте, что Beg1nnnerOS запущена"), true, retry); throw e; }
  const j = await r.json().catch(() => ({ok:false, error: r.status >= 500 ? tr("Программа не смогла выполнить действие (ошибка сервера)") : r.statusText}));
  if (!j.ok) {
    // без текста от программы называем само действие: «Не получилось: «Очистить очередь»»
    const what = ctx.label ? `${tr("Не получилось")}: «${ctx.label.slice(0, 60)}»` : tr("Не получилось выполнить действие");
    if (!ctx.quiet) toast(j.error ? (ctx.label ? `${ctx.label.slice(0, 60)}: ${j.error}` : j.error) : what, true, r.status >= 500 ? retry : null);
    if (j.field) showFieldError(j.field);
    throw new Error(j.error);
  }
  return j.data !== undefined && Object.keys(j).length <= 2 ? j.data : j;
}
// Ошибки API уже показаны пользователю во всплывающем сообщении — не дублируем их в консоли
window.addEventListener("unhandledrejection", e => e.preventDefault());
/** Открывает раздел с полем, где ошибка, подсвечивает его и ставит курсор. */
function showFieldError(field) {
  const el = document.querySelector(`[data-s="${field}"]`);
  if (!el) return;
  const sec = el.closest("main > section");
  if (sec && sec.classList.contains("hidden")) go(sec.id.slice(2));
  const tab = el.closest("[data-tab]");
  if (tab && tab.classList.contains("hidden")) {
    const btn = tab.parentElement.querySelector(`:scope > .tabs button[data-t="${tab.dataset.tab}"]`);
    if (btn) btn.click();
  }
  el.classList.add("field-error");
  const label = el.closest("label");
  if (label) label.classList.add("field-error-label");
  const clear = () => { el.classList.remove("field-error"); if (label) label.classList.remove("field-error-label"); };
  el.addEventListener("input", clear, {once: true});
  el.addEventListener("change", clear, {once: true});
  setTimeout(() => { el.scrollIntoView({block: "center", behavior: "smooth"}); el.focus({preventScroll: true}); }, 60);
}
