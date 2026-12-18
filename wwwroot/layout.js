// ---------- настраиваемый «Эфир»: порядок карточек, скрытие, закрепление ----------
// Раскладка хранится в настройках (ui.live_layout) — попадает в резервные копии, профили и облако.
// Карточки только переносятся (appendChild), а не пересоздаются: их содержимое и обработчики остаются прежними.
const LAY_DEFAULT = {main: ["now", "log"], side: ["quick", "chat"], hidden: [], pinned: []};
const LAY_NAMES = {now: "Сейчас играет", log: "Журнал действий и ошибок", quick: "Быстрые действия", chat: "Сообщение в чат"};
const LAY_FIXED = new Set(["now"]);   // нельзя скрыть
let LAY = null, LAY_EDIT = false, LAY_GRAB = null;
const layCards = () => [...document.querySelectorAll("#live-grid [data-card]")];
const layCol = name => document.querySelector(`#live-grid .live-col[data-col="${name}"]`);
const layName = id => tr(LAY_NAMES[id] || id);
function layNormalize(src) {
  const known = new Set(layCards().map(c => c.dataset.card)), seen = new Set();
  const clean = arr => (Array.isArray(arr) ? arr : []).filter(id => known.has(id) && !seen.has(id) && seen.add(id));
  const l = {main: clean(src && src.main), side: clean(src && src.side)};
  // карточки, о которых раскладка не знает (появились в новой версии), — в конец своей колонки по умолчанию
  for (const col of ["main", "side"]) LAY_DEFAULT[col].forEach(id => { if (known.has(id) && !seen.has(id)) { l[col].push(id); seen.add(id); } });
  known.forEach(id => { if (!seen.has(id)) { l.main.push(id); seen.add(id); } });
  l.hidden = (src && Array.isArray(src.hidden) ? src.hidden : []).filter(id => known.has(id) && !LAY_FIXED.has(id));
  l.pinned = (src && Array.isArray(src.pinned) ? src.pinned : []).filter(id => known.has(id));
  return l;
}
function layApply() {
  LAY = layNormalize((S && S.ui && S.ui.live_layout) || LAY_DEFAULT);
  for (const col of ["main", "side"]) {
    const box = layCol(col);
    const ids = LAY[col].filter(id => LAY.pinned.includes(id)).concat(LAY[col].filter(id => !LAY.pinned.includes(id)));
    const cur = [...box.querySelectorAll(":scope > [data-card]")].map(c => c.dataset.card);
    if (cur.join() !== ids.join())   // переставляем только если порядок изменился — узлы переносятся, не пересоздаются
      ids.forEach(id => { const c = document.querySelector(`#live-grid [data-card="${id}"]`); if (c) box.appendChild(c); });
  }
  layCards().forEach(c => {
    const id = c.dataset.card;
    c.hidden = LAY.hidden.includes(id);
    c.classList.toggle("lay-pinned", LAY.pinned.includes(id));
  });
  layBars(); layHiddenList();
}
function layBars() {
  layCards().forEach(c => {
    const id = c.dataset.card, nm = layName(id);
    let bar = c.querySelector(":scope > .lay-bar");
    if (!bar) {
      bar = document.createElement("div"); bar.className = "lay-bar";
      bar.innerHTML = `<button type="button" class="ib lay-handle" aria-pressed="false">${'<svg class="ic" aria-hidden="true" width="15" height="15" viewBox="0 0 24 24" fill="currentColor"><circle cx="9" cy="6" r="1.6"/><circle cx="15" cy="6" r="1.6"/><circle cx="9" cy="12" r="1.6"/><circle cx="15" cy="12" r="1.6"/><circle cx="9" cy="18" r="1.6"/><circle cx="15" cy="18" r="1.6"/></svg>'}</button><span class="lay-name"></span>
        <button type="button" class="ib lay-pin" aria-pressed="false">${'<svg class="ic" aria-hidden="true" width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M12 17v5M8 3h8l-1 6 3 4H6l3-4z"/></svg>'}</button>
        <button type="button" class="ib lay-hide">${'<svg class="ic" aria-hidden="true" width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M3 3l18 18M10.6 5.1A10 10 0 0 1 12 5c6.5 0 10 7 10 7a17 17 0 0 1-3.2 4.1M6.1 6.1C3.6 7.8 2 12 2 12s3.5 7 10 7a9.7 9.7 0 0 0 5.9-2"/><path d="M9.9 9.9a3 3 0 0 0 4.2 4.2"/></svg>'}</button>`;
      c.prepend(bar);
      const h = bar.querySelector(".lay-handle");
      h.addEventListener("pointerdown", e => layPointerDown(e, c));
      h.addEventListener("keydown", e => layKey(e, c));
      bar.querySelector(".lay-pin").onclick = () => layPin(id);
      bar.querySelector(".lay-hide").onclick = () => layHide(id, true);
    }
    bar.querySelector(".lay-name").textContent = nm;
    const h = bar.querySelector(".lay-handle"); h.setAttribute("aria-label", `${tr("Переместить карточку")} «${nm}»`); h.title = tr("Перетащить");
    const pin = bar.querySelector(".lay-pin"), pinned = LAY.pinned.includes(id);
    pin.setAttribute("aria-pressed", pinned); pin.title = tr(pinned ? "Открепить" : "Закрепить вверху колонки");
    pin.setAttribute("aria-label", `${tr(pinned ? "Открепить" : "Закрепить")} «${nm}»`);
    const hide = bar.querySelector(".lay-hide");
    hide.hidden = LAY_FIXED.has(id); hide.title = tr("Скрыть"); hide.setAttribute("aria-label", `${tr("Скрыть карточку")} «${nm}»`);
  });
}
function layHiddenList() {
  const box = $("lay-hidden");
  const list = LAY.hidden;
  box.hidden = !LAY_EDIT;
  box.innerHTML = `<b>${tr("Скрытые")}:</b>` + (list.length ? list.map(id => `<button class="sm" onclick="layHide('${id}', false)">${ICON.plus}<span>${esc(layName(id))}</span></button>`).join("")
    : `<span class="muted">${tr("нет — скрыть карточку можно кнопкой в её заголовке")}</span>`);
  layCards().forEach(c => { c.hidden = LAY.hidden.includes(c.dataset.card); });
}
function layRead() {
  const l = {main: [], side: [], hidden: LAY.hidden.slice(), pinned: LAY.pinned.slice()};
  for (const col of ["main", "side"]) layCol(col).querySelectorAll(":scope > [data-card]").forEach(c => l[col].push(c.dataset.card));
  return l;
}
function laySave(l) {
  LAY = l; S.ui = S.ui || {}; S.ui.live_layout = JSON.parse(JSON.stringify(l));
  queueSave($("lay-edit"), 400);
}
function laySay(t) { $("lay-live").textContent = ""; setTimeout(() => $("lay-live").textContent = t, 30); }
function layEdit(on) {
  LAY_EDIT = on ?? !LAY_EDIT;
  $("live-grid").classList.toggle("editing", LAY_EDIT);
  $("lay-edit").setAttribute("aria-pressed", LAY_EDIT);
  $("lay-edit-t").textContent = tr(LAY_EDIT ? "Готово" : "Настроить");
  $("lay-reset").hidden = !LAY_EDIT; $("lay-hint").hidden = !LAY_EDIT;
  layApply();
  laySay(tr(LAY_EDIT ? "Режим настройки карточек включён" : "Режим настройки карточек выключен"));
}
function layPin(id) {
  const l = layRead();
  l.pinned = l.pinned.includes(id) ? l.pinned.filter(x => x !== id) : l.pinned.concat(id);
  laySave(l); layApply();
  laySay(`«${layName(id)}»: ${tr(l.pinned.includes(id) ? "закреплена вверху колонки" : "откреплена")}`);
}
function layHide(id, hide) {
  if (hide && LAY_FIXED.has(id)) return;
  const l = layRead();
  l.hidden = hide ? l.hidden.concat(id) : l.hidden.filter(x => x !== id);
  laySave(l); layApply();
  laySay(`«${layName(id)}»: ${tr(hide ? "скрыта" : "снова показана")}`);
}
async function layReset() {
  if (!await confirmDlg({title: "Сбросить расположение карточек?", text: "Порядок, закрепление и скрытые карточки «Эфира» вернутся к стандартным.", okLabel: "Сбросить"})) return;
  laySave(JSON.parse(JSON.stringify(LAY_DEFAULT))); layApply(); laySay(tr("Расположение сброшено"));
}
// место, куда встанет карточка: колонка под указателем и позиция между незакреплёнными карточками
function layTarget(x, y, card) {
  const cols = [layCol("main"), layCol("side")];
  let col = cols.find(c => { const r = c.getBoundingClientRect(); return x >= r.left && x <= r.right; });
  if (!col) col = cols.reduce((a, c) => { const r = c.getBoundingClientRect(), d = Math.abs((r.left + r.right) / 2 - x); return !a || d < a.d ? {c, d} : a; }, null).c;
  const items = [...col.querySelectorAll(":scope > [data-card]:not([hidden])")].filter(c => c !== card);
  let before = null;
  for (const it of items) {
    if (it.classList.contains("lay-pinned")) continue;
    const r = it.getBoundingClientRect();
    if (y < r.top + r.height / 2) { before = it; break; }
  }
  return {col, before};
}
function layPointerDown(e, card) {
  if (e.button !== 0 || card.classList.contains("lay-pinned")) return;
  e.preventDefault();
  const r = card.getBoundingClientRect(), dx = e.clientX - r.left, dy = e.clientY - r.top;
  const ph = document.createElement("div"); ph.className = "lay-ph"; ph.style.height = r.height + "px";
  card.after(ph); document.body.style.userSelect = "none";
  card.classList.add("lay-drag"); card.style.width = r.width + "px"; card.style.left = r.left + "px"; card.style.top = r.top + "px";
  const handle = e.currentTarget; handle.setPointerCapture(e.pointerId);
  const move = ev => {
    card.style.left = (ev.clientX - dx) + "px"; card.style.top = (ev.clientY - dy) + "px";
    const t = layTarget(ev.clientX, ev.clientY, card);
    if (t.before) { if (ph.nextElementSibling !== t.before) t.col.insertBefore(ph, t.before); } else if (ph.parentElement !== t.col || ph.nextElementSibling) t.col.appendChild(ph);
  };
  const up = () => {
    handle.removeEventListener("pointermove", move); handle.removeEventListener("pointerup", up); handle.removeEventListener("pointercancel", up);
    card.classList.remove("lay-drag"); card.style.width = card.style.left = card.style.top = ""; document.body.style.userSelect = "";
    ph.replaceWith(card);
    laySave(layRead()); layApply();
    laySay(layWhere(card));
  };
  handle.addEventListener("pointermove", move); handle.addEventListener("pointerup", up); handle.addEventListener("pointercancel", up);
}
function layWhere(card) {
  const col = card.parentElement, list = [...col.querySelectorAll(":scope > [data-card]:not([hidden])")];
  return `«${layName(card.dataset.card)}»: ${tr("позиция")} ${list.indexOf(card) + 1} ${tr("из")} ${list.length}, ${tr(col.dataset.col === "main" ? "основная колонка" : "боковая колонка")}`;
}
// клавиатура: пробел — взять/отпустить, стрелки — переместить, Esc — отменить
function layKey(e, card) {
  const h = e.currentTarget;
  if (e.key === " " || e.key === "Enter") {
    e.preventDefault();
    if (!LAY_GRAB) {
      if (card.classList.contains("lay-pinned")) { laySay(tr("Закреплённую карточку сначала нужно открепить")); return; }
      LAY_GRAB = {card, parent: card.parentElement, next: card.nextElementSibling};
      card.classList.add("lay-grab"); h.setAttribute("aria-pressed", "true");
      laySay(`${tr("Взята")} ${layWhere(card)}. ${tr("Стрелки — переместить, пробел — отпустить, Esc — отменить")}`);
    } else {
      LAY_GRAB = null; card.classList.remove("lay-grab"); h.setAttribute("aria-pressed", "false");
      laySave(layRead()); layApply(); h.focus();
      laySay(`${tr("Отпущена")} ${layWhere(card)}`);
    }
    return;
  }
  if (!LAY_GRAB || LAY_GRAB.card !== card) return;
  if (e.key === "Escape") {
    e.preventDefault();
    LAY_GRAB.parent.insertBefore(card, LAY_GRAB.next && LAY_GRAB.next.parentElement === LAY_GRAB.parent ? LAY_GRAB.next : null);
    LAY_GRAB = null; card.classList.remove("lay-grab"); h.setAttribute("aria-pressed", "false"); h.focus();
    laySay(tr("Перемещение отменено")); return;
  }
  const col = card.parentElement, sibs = [...col.querySelectorAll(":scope > [data-card]:not([hidden])")], i = sibs.indexOf(card);
  const firstFree = sibs.findIndex(c => !c.classList.contains("lay-pinned") && c !== card);
  if (e.key === "ArrowUp" && i > 0 && !sibs[i - 1].classList.contains("lay-pinned")) col.insertBefore(card, sibs[i - 1]);
  else if (e.key === "ArrowDown" && i < sibs.length - 1) col.insertBefore(card, sibs[i + 1].nextElementSibling);
  else if (e.key === "ArrowLeft" || e.key === "ArrowRight") {
    const other = layCol(col.dataset.col === "main" ? "side" : "main");
    const os = [...other.querySelectorAll(":scope > [data-card]:not([hidden])")].filter(c => !c.classList.contains("lay-pinned"));
    other.insertBefore(card, os[Math.min(i, os.length)] || null);
  } else return;
  e.preventDefault(); h.focus();
  laySay(layWhere(card));
}

// ---------- цвет карточки «Сейчас играет» от обложки ----------
// Уменьшенная копия обложки на canvas → средний цвет без почти чёрных, почти белых и серых пикселей,
// насыщенность и яркость ограничены, чтобы цвет был спокойным. Результат кешируется по адресу обложки.
const TINT_CACHE = new Map();
let TINT_FOR = null;
function npTint(src) {
  const card = document.querySelector("#p-live .card.np");
  const on = !(S && S.ui && S.ui.cover_tint === false);
  if (!on || !src) { TINT_FOR = null; card.classList.remove("tinted"); card.style.removeProperty("--np-tint"); return; }
  if (TINT_FOR === src) return;
  TINT_FOR = src;
  const apply = c => { if (TINT_FOR !== src) return; if (!c) { card.classList.remove("tinted"); card.style.removeProperty("--np-tint"); return; }
    card.style.setProperty("--np-tint", c); card.classList.add("tinted"); };
  if (TINT_CACHE.has(src)) return apply(TINT_CACHE.get(src));
  const img = new Image();
  img.onload = () => { let c = null; try { c = dominantColor(img); } catch (e) {} TINT_CACHE.set(src, c); apply(c); };
  img.onerror = () => { TINT_CACHE.set(src, null); apply(null); };
  // чужие адреса (превью YouTube, Яндекс) — через сервер программы, иначе canvas нельзя прочитать
  img.src = /^(data:|blob:|\/)/.test(src) ? src : "/api/cover?u=" + encodeURIComponent(src);
}
function dominantColor(img) {
  const n = 24, cv = document.createElement("canvas"); cv.width = n; cv.height = n;
  const g = cv.getContext("2d", {willReadFrequently: true}); g.drawImage(img, 0, 0, n, n);
  const d = g.getImageData(0, 0, n, n).data;
  let r = 0, gr = 0, b = 0, w = 0;
  for (let i = 0; i < d.length; i += 4) {
    const R = d[i], G = d[i + 1], B = d[i + 2], A = d[i + 3];
    if (A < 128) continue;
    const mx = Math.max(R, G, B), mn = Math.min(R, G, B), l = (mx + mn) / 510, sat = mx === mn ? 0 : (mx - mn) / (255 - Math.abs(mx + mn - 255));
    if (l < 0.12 || l > 0.92 || sat < 0.18) continue;   // почти чёрные, почти белые и серые не считаем
    const k = sat;                                     // насыщенные пиксели весят больше
    r += R * k; gr += G * k; b += B * k; w += k;
  }
  if (w < 3) return null;
  let [h, s, l] = rgbToHsl(r / w, gr / w, b / w);
  s = Math.min(s, 0.55); l = Math.min(Math.max(l, 0.42), 0.6);
  return `hsl(${Math.round(h)} ${Math.round(s * 100)}% ${Math.round(l * 100)}%)`;
}
function rgbToHsl(r, g, b) {
  r /= 255; g /= 255; b /= 255;
  const mx = Math.max(r, g, b), mn = Math.min(r, g, b), l = (mx + mn) / 2;
  if (mx === mn) return [0, 0, l];
  const d = mx - mn, s = l > 0.5 ? d / (2 - mx - mn) : d / (mx + mn);
  const h = mx === r ? (g - b) / d + (g < b ? 6 : 0) : mx === g ? (b - r) / d + 2 : (r - g) / d + 4;
  return [h * 60, s, l];
}
function blockNow() {
  const c = window.LAST_CUR; if (!c) return;
  const opt = (what, title, sub, dis) => `<button class="blk-opt" ${dis ? "disabled" : ""} onclick="blockDo('${what}')"><b>${title}</b><span>${sub}</span></button>`;
  modal(`<h3 class="u-mt-0">Заблокировать</h3><p class="muted small">Трек сразу пропускается. Снять блокировку можно в «Музыка → Блокировки».</p>
    <div class="blk-list">
      ${opt("track", tr("Только этот трек"), `<span data-noi18n>${esc(c.title)}</span>`)}
      ${opt("artist", tr("Исполнителя"), c.artist ? `<span data-noi18n>${esc(c.artist.split(", ")[0])}</span> — ${tr("все его треки")}` : tr("исполнитель не определён"), !c.artist)}
      ${opt("channel", tr("Канал YouTube"), c.channel ? `<span data-noi18n>${esc(c.channel)}</span> — ${tr("все видео с канала")}` : tr("у трека нет канала YouTube"), !c.channel)}
    </div>
    <div class="row u-mt-4 u-jc-fend"><button onclick="closeModal()">Отмена</button></div>`);
}
async function blockDo(what) {
  closeModal();
  try { const r = await api("/music/block", {what}); if (r && r.message) toast(r.message); } catch (e) {}
}
async function delCustom(id, name) {
  if (!await confirmDlg({title: `Удалить команду ${name}?`, text: "Команда перестанет работать в чате. Это нельзя отменить.", okLabel: "Удалить", danger: true})) return;
  await api(`/commands/custom/${id}`, undefined, "DELETE"); loadCommands();
}
async function loadCommands() {
  CMDS = await api("/commands");
  const tog = (kind, id, on) => `<input type="checkbox" ${on ? "checked" : ""} onchange="api('/commands/toggle',{kind:'${kind}',id:'${id}',enabled:this.checked})">`;
  const EDIT_IC = '<svg class="ic" aria-hidden="true" width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linejoin="round"><path d="M4 20h4L19 9l-4-4L4 16z"/></svg>';
  const DEL_IC = '<svg class="ic" aria-hidden="true" width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round"><path d="M18 6L6 18M6 6l12 12"/></svg>';
  const acc = a => `<span class="pill${a === "everyone" ? "" : " acc"}">${ACCESS[a] || a}</span>`;
  $("c-custom").innerHTML = CMDS.custom.map(c => `<div class="cl">
    <span class="cl-n" data-noi18n>${esc(c.name)}${c.aliases.length ? `<small>${esc(c.aliases.join(" "))}</small>` : ""}</span>
    <span class="cl-r" data-noi18n title="${esc(c.response)}">${esc(c.response)}</span>${acc(c.access)}<span class="num muted small">${c.cooldown} с</span>${tog("custom", c.id, c.enabled)}
    <span class="cl-a"><button class="ib" title="Изменить" aria-label="Изменить ${esc(c.name)}" onclick="editCustom('${c.id}')">${EDIT_IC}</button><button class="ib" title="Удалить" aria-label="Удалить ${esc(c.name)}" data-name="${esc(c.name)}" onclick="delCustom('${c.id}',this.dataset.name)">${DEL_IC}</button></span></div>`).join("")
    || emptyBox("Своих команд пока нет", "Например: !привет → «Привет, {user}! Добро пожаловать на канал»", "Создать команду", "editCustom()");
  $("c-vars").innerHTML = VARS.map(v => `<span class="pill">${v}</span>`).join(" ");
  $("c-std").innerHTML = Object.entries(CMDS.standard).filter(([k, c]) => !c.deleted).map(([k, c]) => `<div class="std">
    <button class="std-b" onclick="editStd('${k}')" title="Изменить"><span class="num">${esc(c.name)}</span><small>${esc(c.desc)}</small></button>${tog("standard", k, c.enabled)}</div>`).join("");
}
function cmdForm(c, isStd) {
  return `<div class="row">
      <label class="f grow"><span>Имя</span><input id="e-name" value="${esc(c.name)}" placeholder="!правила"></label>
      <label class="f grow"><span>Псевдонимы через пробел</span><input id="e-aliases" value="${esc((c.aliases || []).join(" "))}" placeholder="!rules"></label></div>
    <label class="f u-mt-3"><span>${isStd ? "Шаблон ответа ({result} — результат встроенной функции)" : "Ответ"}</span>
      <textarea id="e-text">${esc(isStd ? c.template : c.response)}</textarea></label>
    ${varsHtml(isStd ? ["{result}", ...VARS] : VARS, "e-text")}
    <div class="row u-mt-3">
      <label class="f"><span>Доступ</span><select id="e-access">${accessOptions(c.access)}</select></label>
      <label class="f"><span>${isStd ? "Кулдаун на зрителя, сек" : "Кулдаун, сек"}</span><input type="number" id="e-cd" min="0" value="${c.cooldown}"></label>
      <label class="f"><span>Максимальное случайное число (1–1000)</span><input type="number" id="e-rm" min="1" max="1000" value="${c.random_max}"></label>
      <label class="switch u-mt-4"><input type="checkbox" id="e-on" ${c.enabled ? "checked" : ""}> Включена</label></div>
    <div class="card u-mt-4 u-bg-panel2"><div class="row">
      <input id="p-user" placeholder="Пробный ник" value="Зритель" class="u-w-150px"><input id="p-args" placeholder="Аргументы" class="grow">
      <button onclick="previewCmd()">Показать ответ</button></div><div id="p-out" class="muted u-mt-2">Предпросмотр не отправляет сообщение в Twitch.</div></div>`;
}
async function previewCmd() {
  const out = await api("/commands/preview", {template:$("e-text").value, user:$("p-user").value, args:$("p-args").value, random_max:+$("e-rm").value});
  $("p-out").textContent = out;
}
function cmdBody() {
  return {name:$("e-name").value.trim(), aliases:$("e-aliases").value.trim().split(/\s+/).filter(Boolean), access:$("e-access").value,
    cooldown:+$("e-cd").value, random_max:+$("e-rm").value, enabled:$("e-on").checked};
}
function editCustom(id) {
  const c = CMDS.custom.find(x => x.id === id) || {name:"!", aliases:[], response:"", access:"everyone", cooldown:5, random_max:100, enabled:true};
  modal(`<h2>${id ? "Изменить команду" : "Новая команда"}</h2>${cmdForm(c, false)}
    <div class="row u-mt-4 u-jc-fend"><button onclick="closeModal()">Отмена</button><button class="primary" id="e-save">Сохранить</button></div>`);
  $("e-save").onclick = async () => { await api("/commands/custom", {...cmdBody(), id, response:$("e-text").value}); closeModal(); loadCommands(); toast("Команда сохранена"); };
}
function editStd(k) {
  const c = CMDS.standard[k];
  modal(`<h2>Стандартная команда: ${esc(c.desc)}</h2>${cmdForm(c, true)}
    <div class="muted small u-mt-2">После переименования старое имя перестаёт работать, если не оставить его среди псевдонимов.</div>
    <div class="row u-mt-4 u-jc-fend"><button onclick="closeModal()">Отмена</button><button class="primary" id="e-save">Сохранить</button></div>`);
  $("e-save").onclick = async () => { await api("/commands/standard/" + k, {...cmdBody(), template:$("e-text").value}); closeModal(); loadCommands(); toast("Сохранено"); };
}
