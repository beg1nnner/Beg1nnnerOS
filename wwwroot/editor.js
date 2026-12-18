// ---------- Таймеры ----------
let TIMERS = {repeating:[], viewer:[]};
async function loadTimers() {
  TIMERS = await api("/timers");
  $("c-timers").innerHTML = TIMERS.repeating.map(t => `<tr><td data-noi18n><b>${esc(t.name)}</b></td><td class="ellipsis u-maxw-340px" data-noi18n>${esc(t.text)}</td>
    <td>${t.interval} мин</td><td>${t.min_messages}</td>
    <td><input type="checkbox" ${t.enabled ? "checked" : ""} onchange="api('/timers',{...TIMERS.repeating.find(x=>x.id==='${t.id}'),enabled:this.checked}).then(loadTimers)"></td>
    <td class="row u-fw-nowrap"><button class="sm" onclick="editTimer('${t.id}')">Изменить</button>
    <button class="ib danger" title="Удалить" aria-label="Удалить таймер" onclick="confirmDlg({title:'Удалить таймер?',text:'Таймер перестанет отправлять сообщение в чат. Это нельзя отменить.',okLabel:'Удалить',danger:1}).then(ok=>ok&&api('/timers/${t.id}',undefined,'DELETE').then(loadTimers))">${ICON.trash}</button></td></tr>`).join("")
    || `<tr><td colspan="6">${emptyBox("Таймеров пока нет", "Таймер сам напоминает в чате о правилах, соцсетях или заказе музыки.", "+ Создать таймер", "editTimer()")}</td></tr>`;
  if ($("c-timers-mini")) $("c-timers-mini").innerHTML = TIMERS.repeating.map(t => `<div class="tm-mini">
    <span class="tm-ic"><svg class="ic" aria-hidden="true" width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round"><circle cx="12" cy="13" r="8"/><path d="M12 9v4l2.5 2.5M9 2h6"/></svg></span>
    <button class="tm-b" onclick="editTimer('${t.id}')"><b data-noi18n>${esc(t.name)}</b><small>каждые ${t.interval} мин · от ${t.min_messages} сообщ.</small></button>
    <input type="checkbox" aria-label="Включить таймер" ${t.enabled ? "checked" : ""} onchange="api('/timers',{...TIMERS.repeating.find(x=>x.id==='${t.id}'),enabled:this.checked}).then(loadTimers)"></div>`).join("")
    || emptyBox("Таймеров пока нет", "Например, «Правила чата» каждые 15 минут.", "+ Создать таймер", "editTimer()");
  const now = Date.now() / 1000;
  $("c-vtimers").innerHTML = TIMERS.viewer.map(t => `<tr><td><code>${t.id}</code></td><td data-noi18n>${CreatorName.html(t.name,t.login)}</td><td data-noi18n>${esc(t.text)}</td>
    <td>${fmt(t.due - now)}</td><td><button class="sm danger" onclick="api('/viewer_timers/${t.id}',undefined,'DELETE').then(loadTimers)">Отменить</button></td></tr>`).join("")
    || `<tr><td colspan="5">${emptyBox("Разовых таймеров нет", "Зрители создают их командой !timer 15м текст.")}</td></tr>`;
}
function editTimer(id) {
  const t = TIMERS.repeating.find(x => x.id === id) || {name:"", text:"", interval:15, min_messages:10, enabled:true};
  modal(`<h2>${id ? "Изменить таймер" : "Новый таймер"}</h2>
    <label class="f"><span>Название (для управления)</span><input id="t-name" value="${esc(t.name)}"></label>
    <label class="f u-mt-3"><span>Текст сообщения (публикуется как есть)</span><textarea id="t-text">${esc(t.text)}</textarea></label>
    <div class="row u-mt-3">
      <label class="f"><span>Интервал, мин</span><input type="number" id="t-int" min="1" value="${t.interval}"></label>
      <label class="f"><span>Минимум новых сообщений чата</span><input type="number" id="t-min" min="0" value="${t.min_messages}"></label>
      <label class="switch u-mt-4"><input type="checkbox" id="t-on" ${t.enabled ? "checked" : ""}> Включён</label></div>
    <div class="row u-mt-4 u-jc-fend"><button onclick="closeModal()">Отмена</button><button class="primary" id="t-save">Сохранить</button></div>`);
  $("t-save").onclick = async () => { await api("/timers", {id, name:$("t-name").value, text:$("t-text").value, interval:+$("t-int").value,
    min_messages:+$("t-min").value, enabled:$("t-on").checked}); closeModal(); loadTimers(); toast("Таймер сохранён"); };
}

// ---------- События ----------
const EV_ICO = {
  donation:['<circle cx="12" cy="12" r="9"/><path d="M12 7v10M9.5 9.5h3.5a1.5 1.5 0 0 1 0 3h-2a1.5 1.5 0 0 0 0 3h3.5"/>', "#fb923c"],
  follow:['<path d="M20.8 4.6a5.5 5.5 0 0 0-7.8 0L12 5.7l-1.1-1.1a5.5 5.5 0 0 0-7.8 7.8l1.1 1.1L12 21.3l7.8-7.8 1.1-1.1a5.5 5.5 0 0 0 0-7.8z"/>', "#c4b5fd"],
  sub:['<path d="M12 3l2.8 5.7 6.2.9-4.5 4.4 1 6.2-5.5-2.9-5.5 2.9 1-6.2L3 9.6l6.2-.9z"/>', "#fbbf24"],
  cheer:['<path d="M6 3h12l3 6-9 12L3 9z"/><path d="M3 9h18"/>', "#a78bfa"],
  reward:['<rect x="3" y="8" width="18" height="5" rx="1"/><path d="M5 13v8h14v-8M12 8v13"/>', "#f472b6"],
  raid:['<circle cx="9" cy="8" r="3.5"/><path d="M2 20a7 7 0 0 1 14 0M16 4.5a3.5 3.5 0 0 1 0 7M22 20a7 7 0 0 0-4-6.3"/>', "#38bdf8"],
  hype:['<path d="M13 2L3 14h9l-1 8 10-12h-9z"/>', "#f97316"],
  poll:['<path d="M18 20V10M12 20V4M6 20v-6"/>', "#60a5fa"],
  ad:['<rect x="3" y="5" width="18" height="14" rx="2"/><path d="M8 15l2-6 2 6M8.7 13h2.6M15 9v6"/>', "#94a3b8"],
  online:['<circle cx="12" cy="12" r="2"/><path d="M16.2 7.8a6 6 0 0 1 0 8.4M7.8 16.2a6 6 0 0 1 0-8.4"/>', "#f87171"],
  update:['<path d="M4 20h4L19 9l-4-4L4 16z"/>', "#34d399"],
};
function renderEvents() {
  if (!S || !META.events) return;
  if ($("evs-type") && !$("evs-type").options.length) $("evs-type").innerHTML = Object.entries(META.events).map(([k, e]) => `<option value="${k}">${e.title}</option>`).join("");
  if ($("evs-url")) $("evs-url").textContent = base() + "/events";
  $("ev-list").innerHTML = Object.entries(META.events).map(([k, e]) => {
    const t = S.events.templates[k] || {enabled:false, text:""}, [ico, col] = EV_ICO[k] || EV_ICO.online;
    return `<div class="evl">
      <span class="evl-ic" style="color:${col}"><svg class="ic" aria-hidden="true" width="17" height="17" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round">${ico}</svg></span>
      <span class="evl-n"><b>${e.title}</b><small>${e.vars.map(v => "{" + v + "}").join(" ")}</small></span>
      <button class="evl-t" onclick="editEvent('${k}')" title="Изменить шаблон" data-noi18n>${esc(t.text) || '<span class="muted">пусто</span>'}</button>
      <span class="evl-c"><input type="checkbox" aria-label="В чат" ${t.enabled ? "checked" : ""} onchange="toggleEvent('${k}',this.checked,'enabled')"></span>
      <span class="evl-c"><input type="checkbox" aria-label="На экран" ${(t.screen ?? e.screen_default) ? "checked" : ""} onchange="toggleEvent('${k}',this.checked,'screen')"></span>
      <button class="evl-e" onclick="api('/events/test',{type:'${k}'}).then(()=>toast('Показано в OBS: ${esc(e.title)}'))" title="Показать в OBS" aria-label="Показать в OBS"><svg class="ic" aria-hidden="true" width="13" height="13" viewBox="0 0 24 24" fill="currentColor"><path d="M7 4l13 8-13 8z"/></svg></button>
    </div>`;
  }).join("");
}
async function toggleEvent(k, on, field) {
  field = field || "enabled";
  await api("/settings", {events:{templates:{[k]:{[field]:on}}}}); await loadSettings();
  toast((field === "screen" ? "На экране: " : "В чате: ") + (on ? "включено" : "выключено"));
}
function evScreenTest() { api("/events/test", {type: $("evs-type").value}).then(() => toast("Тестовое событие показано в OBS")); }
function fitVtPrev() { const w = document.querySelector(".vt-prev"), f = w && w.querySelector("iframe"); if (w && f && w.clientWidth) f.style.transform = `scale(${w.clientWidth / 600})`; }
window.addEventListener("resize", fitVtPrev);
function fitEvPrev() { const st = document.querySelector(".ev-stage"), f = $("evs-prev"); if (st && f && st.clientWidth) f.style.transform = `scale(${st.clientWidth / 1920})`; }
window.addEventListener("resize", fitEvPrev);
function evScreenPrev() { const f = $("evs-prev"); if (f) f.src = "/events?preview=1&t=" + Date.now(); }
function editEvent(k) {
  const e = META.events[k], t = S.events.templates[k];
  modal(`<h2>${e.title}</h2><label class="f"><span>Шаблон сообщения</span><textarea id="ev-text">${esc(t.text)}</textarea></label>
    ${varsHtml(e.vars.map(v => "{" + v + "}"), "ev-text")}
    <div class="card u-mt-3 u-bg-panel2"><button class="sm" id="ev-prev">Предпросмотр</button> <span id="ev-out" class="muted"></span></div>
    <div class="row u-mt-4 u-jc-fend"><button onclick="closeModal()">Отмена</button><button class="primary" id="ev-save">Сохранить</button></div>`);
  $("ev-prev").onclick = async () => $("ev-out").textContent = await api("/events/preview", {type:k, text:$("ev-text").value});
  $("ev-save").onclick = async () => { await api("/settings", {events:{templates:{[k]:{text:$("ev-text").value}}}}); closeModal(); await loadSettings(); toast("Шаблон сохранён"); };
}

// ---------- МедиаАлерты ----------
let ALERTS = [];
async function loadAlerts() {
  const d = await api("/alerts"); ALERTS = d.items;
  const thumb = a => a.media ? (a.media_kind === "video" ? `<video src="/media/${encodeURIComponent(a.media)}#t=0.5" muted preload="metadata"></video>` : `<img src="/media/${encodeURIComponent(a.media)}" alt="">`)
    : (a.sound ? '<svg class="ic" aria-hidden="true" width="34" height="34" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.4"><path d="M11 5L6 9H2v6h4l5 4z"/><path d="M15.5 8.5a5 5 0 0 1 0 7M18.5 5.5a9 9 0 0 1 0 13"/></svg>' : '<span class="small">только текст</span>');
  $("al-list").innerHTML = ALERTS.map(a => `<div class="al-card ${a.enabled ? "" : "off"}">
    <div class="al-th">${thumb(a)}<span class="pill l">${a.media ? (a.media_kind === "video" ? "Видео" : "Картинка") : (a.sound ? "Звук" : "Текст")}${a.media && a.sound ? " + звук" : ""}</span><span class="pill r">${a.duration} с</span></div>
    <div class="al-b"><div class="nm"><b data-noi18n title="${esc(a.name)}">${esc(a.name)}</b><input type="checkbox" ${a.enabled ? "checked" : ""} aria-label="Включить алерт" onchange="api('/alerts/toggle',{id:'${a.id}',enabled:this.checked}).then(loadAlerts)"></div>
      <div class="meta"><span class="pill warn">● ${a.cost} баллов</span><span class="pill" data-noi18n>${esc(a.reward_title)}</span></div>
      <label class="vol"><svg class="ic" aria-hidden="true" width="15" height="15" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8"><path d="M11 5L6 9H2v6h4l5 4z"/><path d="M15.5 8.5a5 5 0 0 1 0 7"/></svg><input type="range" min="0" max="100" value="${a.volume}" aria-label="Громкость" oninput="this.nextElementSibling.textContent=this.value;api('/alerts/volume',{id:'${a.id}',volume:+this.value})"><span class="num u-c-fg u-w-24px">${a.volume}</span></label>
      <div class="act"><button class="sm" onclick="api('/alerts/test',{id:'${a.id}'}).then(()=>toast('Тестовый показ отправлен в OBS'))">${ICON.play}<span>Тест</span></button><button class="sm" onclick="editAlert('${a.id}')">Изменить</button><button class="sm danger" onclick="confirmDlg({title:'Удалить алерт?',text:'Алерт и его награда на Twitch будут удалены. Это нельзя отменить.',okLabel:'Удалить алерт',danger:1}).then(ok=>ok&&api('/alerts/${a.id}',undefined,'DELETE').then(loadAlerts))">Удалить</button></div></div></div>`).join("")
    + `<button class="al-new" onclick="editAlert()"><span class="pl">+</span>Новый МедиаАлерт<span class="small muted">картинка, GIF, видео или звук</span></button>`;
}
let AE = null;
function editAlert(id) {
  const a = ALERTS.find(x => x.id === id) || {name:"", media:"", media_kind:null, sound:"", text:"", duration_mode:"manual", duration:5, random_pos:true,
    x:100, y:100, scale:1, volume:80, cooldown_global:30, cooldown_user:0, reward_title:"", cost:300, enabled:true};
  AE = JSON.parse(JSON.stringify(a));
  modal(`<h2>${id ? "Изменить алерт" : "Новый МедиаАлерт"}</h2>
    <div class="row"><label class="f grow"><span>Название (до 60 символов)</span><input id="a-name" maxlength="60" value="${esc(a.name)}"></label>
      <label class="switch u-mt-4"><input type="checkbox" id="a-on" ${a.enabled ? "checked" : ""}> Включён</label></div>
    <div class="row u-mt-3 u-ai-stretch">
      <div class="drop grow" id="a-drop">Изображение / GIF / видео — нажмите или перетащите<div class="small" id="a-media-n">${esc(a.media || "PNG, JPG, GIF, WebP до 12 МБ · MP4, WebM до 50 МБ")}</div></div>
      <div class="drop grow" id="a-sdrop">Отдельный звук<div class="small" id="a-sound-n">${esc(a.sound || "WAV, MP3, OGG до 12 МБ")}</div></div></div>
    <div class="row small u-mt-1"><button class="sm" onclick="AE.media='';AE.media_kind=null;$('a-media-n').textContent='убрано';prev()">Убрать медиа</button>
      <button class="sm" onclick="AE.sound='';$('a-sound-n').textContent='убрано';prev()">Убрать звук</button></div>
    <input type="file" id="a-file" class="hidden" accept=".png,.jpg,.jpeg,.gif,.webp,.mp4,.webm"><input type="file" id="a-sfile" class="hidden" accept=".wav,.mp3,.ogg">
    <label class="f u-mt-3"><span>Текст (необязательно)</span><input id="a-text" value="${esc(a.text)}"></label>
    <div class="row u-mt-3">
      <label class="f"><span>Длительность</span><select id="a-mode"><option value="manual">Вручную</option><option value="file">По длительности файла</option></select></label>
      <label class="f"><span>Секунд (1–3600)</span><input type="number" id="a-dur" min="1" max="3600" step="0.1" value="${a.duration}"></label>
      <label class="f"><span>Масштаб</span><input type="number" id="a-scale" min="0.05" max="5" step="0.05" value="${a.scale}"></label>
      <label class="f"><span>Громкость</span><input type="range" id="a-vol" min="0" max="100" value="${a.volume}"></label></div>
    <div class="row u-mt-3">
      <label class="switch grow"><input type="checkbox" id="a-rand" ${a.random_pos ? "checked" : ""}> Случайное положение при каждом показе</label>
      <label class="f u-minw-90px u-w-110px"><span>X, px</span><input type="number" id="a-x" value="${a.x}"></label>
      <label class="f u-minw-90px u-w-110px"><span>Y, px</span><input type="number" id="a-y" value="${a.y}"></label></div>
    <div class="row u-mt-3">
      <label class="f"><span>Общий кулдаун, сек</span><input type="number" id="a-cdg" min="0" value="${a.cooldown_global}"></label>
      <label class="f"><span>Кулдаун на зрителя, сек</span><input type="number" id="a-cdu" min="0" value="${a.cooldown_user}"></label>
      <label class="f grow"><span>Название награды Twitch (до 45)</span><input id="a-rt" maxlength="45" value="${esc(a.reward_title)}"></label>
      <label class="f u-minw-100px"><span>Цена</span><input type="number" id="a-cost" min="1" value="${a.cost}"></label></div>
    <div class="row u-mt-3"><h3 class="grow u-m-0">Предпросмотр (1920×1080)</h3>
      <label class="switch small"><input type="checkbox" id="a-psound"> со звуком</label><button class="sm" onclick="prev()"><svg class="ic" aria-hidden="true" width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M7 4.5v15l12-7.5z"/></svg><span>Повторить</span></button></div>
    <div class="preview-wrap u-mt-2" id="a-pw"><div class="preview-stage" id="a-stage"></div></div>
    <div class="row u-mt-4 u-jc-fend"><button onclick="closeModal()">Отмена</button><button class="primary" id="a-save">Сохранить алерт</button></div>`);
  $("a-mode").value = a.duration_mode;
  const pick = (drop, input, kindSound) => {
    $(drop).onclick = () => $(input).click();
    $(drop).ondragover = e => { e.preventDefault(); $(drop).classList.add("over"); };
    $(drop).ondragleave = () => $(drop).classList.remove("over");
    $(drop).ondrop = e => { e.preventDefault(); $(drop).classList.remove("over"); if (e.dataTransfer.files[0]) upload(e.dataTransfer.files[0], kindSound); };
    $(input).onchange = () => { if ($(input).files[0]) upload($(input).files[0], kindSound); };
  };
  pick("a-drop", "a-file", false); pick("a-sdrop", "a-sfile", true);
  ["a-text", "a-scale", "a-rand", "a-x", "a-y"].forEach(i => $(i).addEventListener("change", prev));
  $("a-save").onclick = async () => {
    const body = {...AE, id, name:$("a-name").value, text:$("a-text").value, duration_mode:$("a-mode").value, duration:+$("a-dur").value,
      scale:+$("a-scale").value, volume:+$("a-vol").value, random_pos:$("a-rand").checked, x:+$("a-x").value, y:+$("a-y").value,
      cooldown_global:+$("a-cdg").value, cooldown_user:+$("a-cdu").value, reward_title:$("a-rt").value, cost:+$("a-cost").value, enabled:$("a-on").checked};
    await api("/alerts", body); closeModal(); loadAlerts(); toast("Алерт сохранён. Награда синхронизируется с Twitch.");
  };
  requestAnimationFrame(() => { const k = $("a-pw").clientWidth / 1920; $("a-stage").style.transform = `scale(${k})`; prev(); });
}
async function upload(file, isSound) {
  const fd = new FormData(); fd.append("file", file);
  const n = isSound ? "a-sound-n" : "a-media-n"; $(n).textContent = "Загрузка…";
  try {
    const r = await api("/alerts/upload", fd);
    if (isSound !== (r.kind === "audio")) { toast(isSound ? "Нужен звуковой файл" : "Нужно изображение или видео", true); $(n).textContent = "—"; return; }
    if (isSound) AE.sound = r.file; else { AE.media = r.file; AE.media_kind = r.kind; }
    if (!r.duration && (r.kind === "video" || r.kind === "audio")) {
      r.duration = await measureDuration("/media/" + r.file, r.kind);
      if (r.duration) { if (isSound) AE.sound_duration = r.duration; else AE.media_duration = r.duration; }
    }
    $(n).textContent = file.name + (r.duration ? ` · ${r.duration} с` : "");
    if (r.duration || file.name.toLowerCase().endsWith(".gif")) $("a-mode").value = "file";
    if (r.duration) $("a-dur").value = Math.max(+$("a-dur").value, Math.min(3600, Math.ceil(r.duration * 10) / 10));
    prev();
  } catch (e) { $(n).textContent = "Ошибка загрузки"; }
}
function measureDuration(url, kind) {
  return new Promise(res => {
    const el = document.createElement(kind === "audio" ? "audio" : "video");
    el.preload = "metadata"; el.muted = true;
    el.onloadedmetadata = () => res(isFinite(el.duration) ? Math.round(el.duration * 100) / 100 : null);
    el.onerror = () => res(null);
    setTimeout(() => res(null), 8000);
    el.src = url;
  });
}
let prevObj = null, prevTimer = null;
function prev() {
  if (!AE || !$("a-stage")) return;
  if (prevObj) prevObj.remove(); clearTimeout(prevTimer);
  const a = {...AE, text:$("a-text").value, scale:+$("a-scale").value || 1, volume:+$("a-vol").value, random_pos:$("a-rand").checked,
    x:+$("a-x").value, y:+$("a-y").value, media_url:AE.media ? "/media/" + AE.media : "", sound_url:AE.sound ? "/media/" + AE.sound : ""};
  prevObj = renderAlert($("a-stage"), a, {width:1920, height:1080, muted:!$("a-psound").checked, master:ST ? ST.alerts.volume : 100});
  prevTimer = setTimeout(() => { if (prevObj) prevObj.remove(); prevObj = null; }, (+$("a-dur").value || 5) * 1000);
}

// ---------- темы ----------
const UI_THEMES = {
  studio:   ["Студия", ["#09090c", "#111116", "#8b5cf6", "#f4f4f7"]],
  twitch:   ["Twitch (классика)", ["#0f0f14", "#17171f", "#9146ff", "#e8e8ef"]],
  light:    ["Светлая", ["#f4f4f8", "#ffffff", "#7c3aed", "#1b1b24"]],
  midnight: ["Полночь", ["#0b1020", "#111a30", "#3b82f6", "#e3e9f7"]],
  neon:     ["Неон", ["#07070d", "#151526", "#ff2bd6", "#2de2ff"]],
  graphite: ["Графит", ["#121212", "#242424", "#d4d4d4", "#ececec"]],
  sunset:   ["Закат", ["#1a1013", "#2e1c22", "#ff7a45", "#fbeee6"]],
  forest:   ["Лес", ["#0d1411", "#1a2720", "#22c55e", "#e4f1e8"]],
};
const OV_THEMES = {
  studio:  ["Студия", "Как программа: тёмная карточка, обложка-пластинка"],
  classic: ["Классика", "Карточка с акцентной полосой"],
  minimal: ["Минимал", "Только текст с тенью, без фона"],
  neon:    ["Неон", "Светящаяся рамка и заголовок"],
  vinyl:   ["Винил", "Вращающаяся пластинка"],
  bar:     ["Полоса", "Одна строка внизу кадра"],
  glass:   ["Стекло", "Светлая матовая карточка"],
  retro:   ["Терминал", "Моноширинный шрифт, ASCII-прогресс"],
};
function applyUiTheme(t) {
  document.documentElement.dataset.theme = t;
  try { if (window.chrome && chrome.webview) chrome.webview.postMessage({type: "theme", theme: t}); } catch (e) {}   // заголовок окна — в цвет темы
  try { localStorage.setItem("hub-theme", t); } catch (e) {}
}
function renderUiThemes() {
  const cur = S.ui.theme || "studio";
  $("ui-themes").innerHTML = Object.entries(UI_THEMES).map(([k, [name, sw]]) => `<button class="theme-card ${k === cur ? "on" : ""}" onclick="setUiTheme('${k}')">
    <div class="sw">${sw.map(c => `<i style="background:${c}"></i>`).join("")}</div>${name}</button>`).join("");
}
async function setUiTheme(t) {
  applyUiTheme(t);
  await api("/settings", {ui:{theme:t}}); S.ui.theme = t; renderUiThemes();
}
let ovThemesBuilt = "";
function renderOverlayThemes() {
  const cur = S.overlay.theme || "classic";
  const key = Object.keys(OV_THEMES).join();
  const visible = !document.querySelector('#p-music [data-tab="overlay"]').classList.contains("hidden");
  if (ovThemesBuilt !== key && visible) {
    $("ov-themes").innerHTML = Object.entries(OV_THEMES).map(([k, [name, desc]]) => `<div class="ov-card" data-k="${k}" onclick="setOvTheme('${k}')">
      <div class="thumb"><iframe src="/?demo&theme=${k}" loading="lazy" tabindex="-1"></iframe></div>
      <div class="name">${name} <span class="muted small u-fw-400">— ${desc}</span></div></div>`).join("");
    ovThemesBuilt = key;
  }
  document.querySelectorAll("#ov-themes .ov-card").forEach(c => c.classList.toggle("on", c.dataset.k === cur));
  const custom = $("ov-custom").checked;
  ["overlay.accent", "overlay.text_color", "overlay.background"].forEach(k => {
    const el = document.querySelector(`[data-s="${k}"]`); el.disabled = !custom; el.closest("label").style.opacity = custom ? 1 : .45;
  });
}
async function setOvTheme(t) {
  await api("/settings", {overlay:{theme:t}}); S.overlay.theme = t;
  renderOverlayThemes(); $("ov-frame").src = "/?demo&t=" + Date.now();
  toast("Тема плеера: " + OV_THEMES[t][0]);
}
$("ov-custom").addEventListener("change", () => renderOverlayThemes());

// ---------- чат в OBS ----------
const CHAT_THEMES = {
  studio:  ["Студия", "Как программа: тёмные карточки"],
  classic: ["Классика", "Ник цветом, текст с тенью"],
  cards:   ["Карточки", "Каждое сообщение в карточке"],
  bubbles: ["Пузыри", "Облачка, ник над сообщением"],
  neon:    ["Неон", "Светящиеся ники"],
  retro:   ["Терминал", "Моноширинный, зелёный"],
  compact: ["Компакт", "Мелко, в одну строку"],
  light:   ["Светлая", "Белые карточки"],
};
let chatThemesBuilt = false;
function renderChatThemes(reloadPreview) {
  if (!S || !$("chat-themes")) return;
  const cur = S.chat_overlay.theme || "classic";
  const visible = !document.querySelector('#p-chat [data-tab="obschat"]').classList.contains("hidden");
  if (!chatThemesBuilt && visible) {
    $("chat-themes").innerHTML = Object.entries(CHAT_THEMES).map(([k, [name, desc]]) => `<div class="ov-card" data-k="${k}" onclick="setChatTheme('${k}')">
      <div class="thumb u-h-150px"><iframe src="/chat?demo&theme=${k}&size=14" loading="lazy" tabindex="-1"
        class="u-w-100 u-h-100 u-transform-none u-l-0 u-t-0"></iframe></div>
      <div class="name">${name} <span class="muted small u-fw-400">— ${desc}</span></div></div>`).join("");
    chatThemesBuilt = true;
  }
  document.querySelectorAll("#chat-themes .ov-card").forEach(c => c.classList.toggle("on", c.dataset.k === cur));
  $("chat-url").textContent = base() + "/chat";
  if (visible && reloadPreview) $("chat-frame").src = "/chat?demo&t=" + Date.now();
}
async function setChatTheme(t) {
  await api("/settings", {chat_overlay: {theme: t}}); S.chat_overlay.theme = t;
  renderChatThemes(true); toast("Тема чата: " + CHAT_THEMES[t][0]);
}

// ---------- инструменты ----------
let TOOLS = null;
async function loadTools(devicesOnly) {
  TOOLS = await api("/tools");
  const sh = TOOLS.shazam, tr = TOOLS.translate;
  const cur = S.tools.shazam.device;
  $("sh-dev").innerHTML = '<option value="">Устройство по умолчанию</option>' + sh.devices.map(d => `<option value="${esc(d.id)}" ${d.id === cur ? "selected" : ""}>${esc(d.name)}</option>`).join("");
  if (devicesOnly) { toast(`Найдено устройств: ${sh.devices.length}`); }
  $("sh-avail").innerHTML = sh.available ? `Состояние: ${esc(sh.state)}` + (sh.last && sh.last.text ? ` · последний результат: <b>${esc(sh.last.text)}</b>` : "") : `<span class="err">${esc(sh.why)}</span>`;
  $("tr-avail").innerHTML = tr.status ? `Сервер перевода: ${esc(tr.status)}` : "";
  for (const [k, st] of Object.entries(TOOLS.hotkeys || {})) if ($("hk-" + k)) $("hk-" + k).innerHTML = `<span class="${st === "работает" ? "ok" : "muted"}">${esc(st)}</span>`;
  $("tray-status").textContent = "Состояние значка: " + TOOLS.tray;
  const da = TOOLS.donationalerts; $("da-status").textContent = da.status; $("da-status").className = "pill " + (da.connected ? "ok" : ""); accState("acc-da", !!da.connected);
}
async function shazamNow() {
  $("sh-btn").disabled = true; $("sh-out").textContent = "Запись 10 секунд и распознавание…";
  try { $("sh-out").textContent = await api("/tools/shazam", {}); } catch (e) { $("sh-out").textContent = ""; }
  finally { $("sh-btn").disabled = false; loadTools(); }
}
async function trTest() {
  const r = await api("/tools/translate/test", {text:$("tr-in").value});
  $("tr-out").textContent = `[${r.source}] ${r.text}`;
}
async function trLanguages() {
  await flushSave();
  $("tr-langs").textContent = "Проверяю…";
  try {
    const langs = await api("/tools/translate/languages", {});
    $("tr-langs").innerHTML = `<span class="ok">Сервер отвечает.</span> Языки: ` + langs.map(l => `<code>${esc(l.code)}</code> ${esc(l.name)}`).join(", ");
  } catch (e) { $("tr-langs").textContent = ""; }
}
async function layoutTest() {
  const r = await api("/tools/layout", {text:$("ly-in").value});
  $("ly-out").textContent = r ? "Исправлено: " + r : "Ошибочная раскладка не обнаружена — сообщение не изменится";
}

// ---------- копии ----------
async function importSettings(inp) {
  const f = inp.files && inp.files[0]; inp.value = ""; if (!f) return;
  if (!await confirmDlg({title: "Перенести настройки из файла?", text: `«${f.name}». Текущие настройки сохранятся отдельной резервной копией, программа перезапустится.`, okLabel: "Перенести и перезапустить"})) return;
  const fd = new FormData(); fd.append("file", f);
  try { const r = await api("/settings/import", fd); toast(r.message || "Настройки перенесены"); setTimeout(() => location.reload(), 4000); } catch (e) {}
}
async function restoreBackup(name) {
  if (!await confirmDlg({title: "Восстановить резервную копию?", text: `«${name}». Текущее состояние сохранится отдельной копией.`, okLabel: "Восстановить"})) return;
  const r = await api("/backups/restore", {name}); toast(r.message);
}
async function loadBackups() {
  const list = await api("/backups");
  $("backups").innerHTML = list.map(b => `<div class="list-item"><span class="grow mono">${esc(b.name)}</span><span class="small muted">${Math.round(b.size / 1024)} КБ</span>
    <button class="sm" data-name="${esc(b.name)}" onclick="restoreBackup(this.dataset.name)">Восстановить</button></div>`).join("")
    || '<span class="muted small">Копий пока нет</span>';
}
