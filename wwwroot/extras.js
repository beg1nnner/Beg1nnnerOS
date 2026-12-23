// ================= ДОПОЛНИТЕЛЬНО =================
let PRO = null, editingTheme = null;
const PLAYER_BASES = {classic:"Классика", minimal:"Минимал", neon:"Неон", vinyl:"Винил", bar:"Полоса", glass:"Стекло", retro:"Терминал"};
const CHAT_BASE_NAMES = {classic:"Классика", cards:"Карточки", bubbles:"Пузыри", neon:"Неон", retro:"Терминал", compact:"Компакт", light:"Светлая"};

async function loadPro() {
  try { PRO = await api("/pro"); } catch (e) { return; }
  if (!S) return;
  renderThemes(); renderGiveaway(PRO.giveaway); renderProfiles(); renderCloud();
}

// ---------- свои темы ----------
function renderThemes() {
  const list = (S.pro && S.pro.themes) || [];
  $("th-list").innerHTML = list.map(t => {
    const used = (t.kind === "player" ? S.overlay.theme : t.kind === "wheel" ? S.wheel.theme : S.chat_overlay.theme) === "custom:" + t.id;
    const baseName = (t.kind === "player" ? PLAYER_BASES : t.kind === "wheel" ? WHEEL_BASES : CHAT_BASE_NAMES)[t.base] || t.base;
    return `<tr><td><b data-noi18n>${esc(t.name)}</b> <span class="small muted">custom:${esc(t.id)}</span></td><td>${t.kind === "player" ? "Плеер" : t.kind === "wheel" ? "Колесо фортуны" : "Чат в OBS"}</td>
      <td>${esc(baseName)}</td><td>${used ? `<span class="ok ic-tx">${ICON.check}<span>выбрана</span></span>` : `<button class="sm" onclick="applyTheme('${t.id}','${t.kind}')">Применить</button>`}</td>
      <td class="u-ta-right"><button class="sm" onclick="editTheme('${t.id}')">Изменить</button>
      <button class="sm" title="Копия" onclick="themeDuplicate('${t.id}')">⧉</button>
      <button class="ib danger" title="Удалить" aria-label="Удалить тему" onclick="confirmDlg({title:'Удалить тему?',text:'Тема пропадёт из списка, а оверлеи с ней вернутся к стандартному виду. Это нельзя отменить.',okLabel:'Удалить тему',danger:1}).then(async ok=>{if(!ok)return;await api('/pro/themes/${t.id}',undefined,'DELETE');await loadSettings();renderThemes();})">${ICON.trash}</button></td></tr>`;
  }).join("") || '<tr><td colspan="5" class="muted">Своих тем пока нет — создайте тему плеера или чата</td></tr>';
}
async function applyTheme(id, kind) {
  const body = kind === "player" ? {overlay: {theme: "custom:" + id}} : kind === "wheel" ? {wheel: {theme: "custom:" + id}} : {chat_overlay: {theme: "custom:" + id}};
  await api("/settings", body); await loadSettings(); renderThemes(); toast("Тема применена — OBS обновится сам");
}
function hexToRgb(h) { h = (h || "#000000").replace("#", ""); if (h.length === 3) h = h.split("").map(c => c + c).join("");
  return [parseInt(h.slice(0,2),16) || 0, parseInt(h.slice(2,4),16) || 0, parseInt(h.slice(4,6),16) || 0]; }
const rgbToHex = (r, g, b) => "#" + [r, g, b].map(x => Math.max(0, Math.min(255, Math.round(x))).toString(16).padStart(2, "0")).join("");
function parseColor(c, defHex) {
  c = String(c || "").trim();
  let m = c.match(/^rgba?\(\s*([\d.]+)[\s,]+([\d.]+)[\s,]+([\d.]+)(?:[\s,/]+([\d.]+%?))?\s*\)$/i);
  if (m) { let a = m[4] === undefined ? 1 : (m[4].endsWith("%") ? parseFloat(m[4]) / 100 : parseFloat(m[4])); return {hex: rgbToHex(+m[1], +m[2], +m[3]), a}; }
  if (/^#[0-9a-f]{6}([0-9a-f]{2})?$/i.test(c)) return {hex: c.slice(0, 7), a: c.length === 9 ? parseInt(c.slice(7), 16) / 255 : 1};
  if (/^#[0-9a-f]{3}$/i.test(c)) return {hex: rgbToHex(...hexToRgb(c)), a: 1};
  if (c === "transparent") return {hex: defHex, a: 0};
  return {hex: defHex, a: 1};
}
// Схема конструктора тем: раздел → поля. kinds — для каких тем поле показывается.
const TH_SECTIONS = [
  ["Цвета и фон", [
    {k: "accent", l: "Акцент", t: "color", d: "#9146ff"},
    {k: "accent2", l: "Второй акцент (градиенты)", t: "color", d: "#f472b6"},
    {k: "bg_type", l: "Тип фона", t: "sel", d: "solid", o: {solid: "Сплошной", gradient: "Градиент", glass: "Стекло (размытие)", none: "Без фона"}},
    {k: "bgc", l: "Цвет фона", t: "color", d: "#101016"},
    {k: "bga", l: "Непрозрачность фона", t: "range", min: 0, max: 100, u: "%", d: 78},
    {k: "bg2", l: "Второй цвет градиента", t: "color", d: "#2a1655", when: t => t.bg_type === "gradient"},
    {k: "grad_angle", l: "Угол градиента", t: "range", min: 0, max: 360, u: "°", d: 135},
    {k: "blur", l: "Размытие стекла", t: "range", min: 0, max: 30, u: " px", d: 12, when: t => t.bg_type === "glass"},
    {k: "text_color", l: "Текст", t: "color", d: "#ffffff"},
    {k: "muted_color", l: "Второстепенный текст", t: "color", d: "#c9c3dc"},
    {k: "mention_color", l: "Упоминания (@ник)", t: "color", d: "#ffd166", kinds: ["chat"]},
  ]],
  ["Форма и рамка", [
    {k: "radius", l: "Скругление", t: "range", min: 0, max: 60, u: " px", d: 14},
    {k: "padding", l: "Внутренние отступы", t: "range", min: 0, max: 40, u: " px", d: 14},
    {k: "gap", l: "Расстояние между блоками", t: "range", min: 0, max: 40, u: " px", d: 8},
    {k: "stripe", l: "Полоска акцента слева", t: "range", min: 0, max: 12, u: " px", d: 4},
    {k: "border_width", l: "Рамка", t: "range", min: 0, max: 12, u: " px", d: 0},
    {k: "border_style", l: "Вид рамки", t: "sel", d: "solid", o: {solid: "Сплошная", dashed: "Штрих", dotted: "Точки", double: "Двойная", gradient: "Градиент акцентов"}},
    {k: "border_color", l: "Цвет рамки", t: "color", d: "#ffffff"},
  ]],
  ["Текст", [
    {k: "font", l: "Шрифт", t: "font", d: ""},
    {k: "font_scale", l: "Размер текста", t: "range", min: 60, max: 180, u: "%", d: 100},
    {k: "weight", l: "Жирность", t: "sel", d: "700", o: {400: "Обычный", 500: "Средний", 600: "Полужирный", 700: "Жирный", 800: "Очень жирный", 900: "Чёрный"}},
    {k: "letter_spacing", l: "Межбуквенный интервал", t: "range", min: -2, max: 8, step: .5, u: " px", d: 0},
    {k: "line_height", l: "Межстрочный интервал", t: "range", min: 100, max: 190, u: "%", d: 130},
    {k: "text_shadow", l: "Тень текста", t: "sel", d: "none", o: {none: "Без тени", soft: "Мягкая", outline: "Обводка", glow: "Свечение акцентом"}},
    {k: "uppercase", l: "ЗАГЛАВНЫЕ буквы", t: "check", d: false},
  ]],
  ["Тени и анимация", [
    {k: "shadow", l: "Тень блока", t: "sel", d: "soft", o: {none: "Без тени", soft: "Мягкая", strong: "Сильная", glow: "Свечение акцентом"}},
    {k: "shadow_color", l: "Цвет тени", t: "color", d: "#000000"},
    {k: "anim", l: "Появление", t: "sel", d: "slide-up", o: {none: "Без анимации", fade: "Проявление", "slide-up": "Снизу", "slide-left": "Слева", "slide-right": "Справа", pop: "Увеличение", bounce: "Прыжок"}},
    {k: "anim_ms", l: "Скорость появления", t: "range", min: 100, max: 2000, step: 50, u: " мс", d: 400},
  ]],
  ["Плеер", [
    {k: "show_label", l: "Надпись над названием", t: "check", d: true},
    {k: "label_text", l: "Текст надписи", t: "text", d: "", ph: "Сейчас играет"},
    {k: "eq", l: "Анимированный эквалайзер", t: "check", d: false},
    {k: "title_lines", l: "Строк в названии", t: "range", min: 1, max: 3, d: 2},
    {k: "marquee", l: "Бегущая строка для длинных названий", t: "check", d: false},
    {k: "bar_height", l: "Полоса прогресса (0 — скрыть)", t: "range", min: 0, max: 16, u: " px", d: 5},
    {k: "bar_style", l: "Цвет полосы", t: "sel", d: "accent", o: {accent: "Акцент", gradient: "Градиент акцентов", rainbow: "Радуга", striped: "Бегущие полоски"}},
    {k: "show_time", l: "Время трека", t: "check", d: true},
    {k: "queue_label", l: "Заголовок очереди", t: "text", d: "", ph: "Далее"},
    {k: "queue_scale", l: "Размер очереди", t: "range", min: 60, max: 130, u: "%", d: 100},
  ], ["player"]],
  ["Сообщения чата", [
    {k: "name_color", l: "Цвет ника", t: "sel", d: "user", o: {user: "Цвет зрителя из Twitch", accent: "Акцент", text: "Как текст"}},
    {k: "name_layout", l: "Ник", t: "sel", d: "inline", o: {inline: "В строку с сообщением", above: "Над сообщением"}},
    {k: "show_colon", l: "Двоеточие после ника", t: "check", d: true},
    {k: "emote_scale", l: "Размер смайлов", t: "range", min: 60, max: 250, u: "%", d: 100},
  ], ["chat"]],
];
// Готовые палитры: акцент, второй акцент, фон, второй цвет фона, текст, второстепенный текст
const TH_PALETTES = {
  "Twitch": ["#9146ff", "#f472b6", "#101016", "#2a1655", "#ffffff", "#c9c3dc"],
  "Неон": ["#ff2bd6", "#22d3ee", "#0b0614", "#1b0b33", "#ffffff", "#e9d5ff"],
  "Закат": ["#fb7185", "#f59e0b", "#1c0f14", "#3b1530", "#fff7ed", "#fecdd3"],
  "Океан": ["#38bdf8", "#22d3ee", "#06131f", "#0b2e4a", "#f0f9ff", "#bae6fd"],
  "Мята": ["#34d399", "#a3e635", "#07160f", "#0f2a1f", "#ecfdf5", "#a7f3d0"],
  "Лава": ["#ef4444", "#f97316", "#140707", "#2b0d0d", "#fff1f2", "#fecaca"],
  "Лёд": ["#93c5fd", "#e0f2fe", "#0f172a", "#1e293b", "#f8fafc", "#cbd5e1"],
  "Золото": ["#fbbf24", "#fde68a", "#14110a", "#2a2010", "#fffbeb", "#fde68a"],
  "Пастель": ["#a78bfa", "#f9a8d4", "#fdf4ff", "#ede9fe", "#3b0764", "#6b21a8"],
  "Монохром": ["#ffffff", "#a1a1aa", "#0a0a0a", "#27272a", "#fafafa", "#a1a1aa"],
  "Кибер": ["#facc15", "#22d3ee", "#0a0a0a", "#111827", "#fef9c3", "#67e8f9"],
  "Сакура": ["#f472b6", "#fda4af", "#1a0b14", "#3a1027", "#fff1f2", "#fbcfe8"],
};
let thDraft = null;
const thFields = kind => TH_SECTIONS.filter(s => !s[2] || s[2].includes(kind)).flatMap(s => s[1].filter(f => !f.kinds || f.kinds.includes(kind)));
function thDefaults(kind) {
  const d = {name: "", base: "classic", css: ""};
  for (const f of thFields(kind)) d[f.k] = f.d;
  return d;
}
/** Тема из сохранённой (или импортированной) записи → черновик редактора. */
function thFromTheme(t, kind) {
  const d = thDefaults(kind);
  for (const k of Object.keys(d)) if (t[k] !== undefined && t[k] !== null) d[k] = t[k];
  const bg = parseColor(t.background || "rgba(16,16,22,0.78)", "#101016");
  d.bgc = bg.hex; d.bga = Math.round(bg.a * 100);
  for (const f of thFields(kind)) if (f.t === "color") d[f.k] = parseColor(d[f.k], f.d).hex;
  if (t.stripe === undefined && t.id) d.stripe = t.base === "classic" ? 5 : 0;   // тема из старой версии
  d.weight = String(d.weight);
  return d;
}
function thRenderFields() {
  const kind = editingTheme.kind, t = thDraft;
  $("th-fields").innerHTML = TH_SECTIONS.filter(s => !s[2] || s[2].includes(kind)).map(([title, fields], si) => {
    const items = fields.filter(f => (!f.kinds || f.kinds.includes(kind)) && (!f.when || f.when(t))).map(f => {
      const id = "thf-" + f.k, v = t[f.k];
      if (f.t === "color") return `<label class="f"><span>${f.l}</span><input type="color" id="${id}" value="${esc(v)}" oninput="thSet('${f.k}',this.value)"></label>`;
      if (f.t === "range") return `<label class="f"><span>${f.l}: <b id="${id}-v">${v}${f.u || ""}</b></span><input type="range" id="${id}" min="${f.min}" max="${f.max}" step="${f.step || 1}" value="${v}"
        oninput="$('${id}-v').textContent=this.value+'${f.u || ""}';thSet('${f.k}',+this.value)"></label>`;
      if (f.t === "sel") return `<label class="f"><span>${f.l}</span><select id="${id}" onchange="thSet('${f.k}',this.value,true)">${Object.entries(f.o).map(([k, n]) => `<option value="${k}"${String(v) === String(k) ? " selected" : ""}>${n}</option>`).join("")}</select></label>`;
      if (f.t === "check") return `<label class="switch"><input type="checkbox" id="${id}"${v ? " checked" : ""} onchange="thSet('${f.k}',this.checked)"> ${f.l}</label>`;
      if (f.t === "font") return `<label class="f"><span>${f.l}</span><input id="${id}" value="${esc(v)}" list="th-fonts" placeholder="как в основе" oninput="thSet('${f.k}',this.value)"></label>`;
      return `<label class="f"><span>${f.l}</span><input id="${id}" value="${esc(v)}" maxlength="30" placeholder="${esc(f.ph || "")}" oninput="thSet('${f.k}',this.value)"></label>`;
    }).join("");
    const open = THF_OPEN.has(si) ? " open" : "";
    return `<details class="th-sec" data-si="${si}"${open} ontoggle="this.open?THF_OPEN.add(${si}):THF_OPEN.delete(${si})"><summary>${icTx(TH_SEC_IC[title] || "frame", title)}</summary><div class="th-grid">${items}</div></details>`;
  }).join("") + `<datalist id="th-fonts">${["Segoe UI", "Arial", "Verdana", "Tahoma", "Trebuchet MS", "Georgia", "Times New Roman", "Consolas", "Courier New", "Impact", "Comic Sans MS", "Bahnschrift", "Segoe Print", "Segoe Script", "Franklin Gothic Medium", "Candara", "Corbel", "Lucida Console"].map(f => `<option>${f}</option>`).join("")}</datalist>`;
}
const THF_OPEN = new Set([0]);
const TH_SEC_IC = {"Цвета и фон": "palette", "Форма и рамка": "frame", "Текст": "type", "Тени и анимация": "spark", "Плеер": "music", "Сообщения чата": "chat"};
function thSet(k, v, rerender) {
  thDraft[k] = v;
  if (rerender || k === "bg_type") thRenderFields();
  themePreview();
}
function thPalette(name) {
  const [a, a2, bg, bg2, tx, mu] = TH_PALETTES[name];
  Object.assign(thDraft, {accent: a, accent2: a2, bgc: bg, bg2, text_color: tx, muted_color: mu, border_color: a2});
  thRenderFields(); themePreview();
}
function editTheme(id, kind, imported) {
  const t = id ? S.pro.themes.find(x => x.id === id) : null;
  kind = t ? t.kind : kind;
  editingTheme = {id: t ? t.id : "", kind};
  const bases = kind === "player" ? PLAYER_BASES : kind === "wheel" ? WHEEL_BASES : CHAT_BASE_NAMES;
  $("th-base").innerHTML = Object.entries(bases).map(([k, v]) => `<option value="${k}">${v}</option>`).join("");
  thDraft = t ? thFromTheme(t, kind) : imported ? thFromTheme(imported, kind) : thDefaults(kind);
  if (!t && !imported) { thDraft.name = ""; }
  $("th-title").textContent = (t ? "Тема: " + t.name : imported ? "Импорт темы" : "Новая тема") + (kind === "player" ? " · плеер" : kind === "wheel" ? " · колесо" : " · чат в OBS");
  $("th-name").value = thDraft.name || ""; $("th-base").value = thDraft.base || "classic"; $("th-css").value = thDraft.css || "";
  $("th-pal").innerHTML = Object.entries(TH_PALETTES).map(([n, c]) =>
    `<button class="sm" onclick="thPalette('${n}')"><i style="background:linear-gradient(90deg,${c[2]} 0 34%,${c[0]} 34% 67%,${c[1]} 67%)"></i>${n}</button>`).join("");
  thRenderFields();
  $("th-prevnote").textContent = kind === "player" ? "Демо-трек с прогрессом и очередью." : kind === "wheel" ? "Пример колеса; цвета секторов задаются в самом колесе." : "Демо-сообщения появляются каждые пару секунд — видно анимацию.";
  $("th-editor").classList.remove("hidden");
  const src = kind === "player" ? "/?demo&preview=1" : kind === "wheel" ? "/wheel?demo&preview=1" : "/chat?demo&size=22";
  $("th-frame").onload = () => setTimeout(themePreview, 300);
  $("th-frame").src = src;
  themePrevBg();
  themePreview();
  $("th-editor").scrollIntoView({behavior: "smooth", block: "start"});
}
function themeData() {
  const d = Object.assign({}, thDraft);
  const [r, g, b] = hexToRgb(d.bgc);
  d.background = `rgba(${r},${g},${b},${(d.bga / 100).toFixed(2)})`;
  delete d.bgc; delete d.bga;
  return Object.assign(d, {id: editingTheme.id, kind: editingTheme.kind, name: $("th-name").value.trim(), base: $("th-base").value, css: $("th-css").value});
}
function themePreview() {
  if (!editingTheme) return;
  thDraft.base = $("th-base").value; thDraft.css = $("th-css").value;
  try { $("th-frame").contentWindow.postMessage({type: "b1-theme", theme: themeData()}, "*"); } catch (e) {}
}
function themePrevBg() { $("th-prevbox").className = "th-prevbox " + $("th-prevbg").value; }
document.querySelectorAll("[data-th]").forEach(el => el.addEventListener("input", themePreview));
function closeTheme() { editingTheme = null; $("th-editor").classList.add("hidden"); $("th-frame").src = "about:blank"; }
function themeReset() {
  // действие обратимое (тема ещё не сохранена) — сбрасываем сразу и даём «Отменить»
  const prev = {draft: JSON.parse(JSON.stringify(thDraft)), css: $("th-css").value};
  const name = $("th-name").value; thDraft = thDefaults(editingTheme.kind); thDraft.name = name;
  $("th-css").value = ""; thRenderFields(); themePreview();
  toast("Тема сброшена к стандартной", false, {label: "Отменить", run: () => { thDraft = prev.draft; $("th-css").value = prev.css; thRenderFields(); themePreview(); }});
}
// Код темы: можно отправить другу или выложить в Telegram, а потом импортировать
function themeExport() {
  const d = themeData(); delete d.id;
  const code = "B1THEME:" + btoa(unescape(encodeURIComponent(JSON.stringify(d))));
  copy(code); toast("Код темы скопирован — его можно отправить другу");
}
async function themeImport() {
  const code = await promptDlg({title: "Импорт темы", text: "Вставьте код темы, который вам прислали. Он начинается с B1THEME:", placeholder: "B1THEME:…", okLabel: "Импортировать"}) || "";
  if (!code.trim()) return;
  try {
    const t = JSON.parse(decodeURIComponent(escape(atob(code.trim().replace(/^B1THEME:/, "")))));
    if (t.kind !== "player" && t.kind !== "chat") throw new Error();
    editTheme(null, t.kind, t);
    $("th-name").value = (t.name || "Импорт") + " (импорт)";
    toast("Тема загружена — проверьте и нажмите «Сохранить»");
  } catch (e) { toast("Не удалось прочитать код темы"); }
}
function themeDuplicate(id) {
  const t = S.pro.themes.find(x => x.id === id); if (!t) return;
  editTheme(null, t.kind, t); $("th-name").value = t.name + " (копия)";
}
async function saveTheme(apply) {
  const t = await api("/pro/themes", themeData());
  editingTheme.id = t.id;
  await loadSettings();
  if (apply) await applyTheme(t.id, t.kind);
  else toast("Тема сохранена");
  renderThemes();
}

// ---------- статистика стримов ----------
const dt = ts => new Date(ts * 1000).toLocaleString("ru-RU", {day: "2-digit", month: "2-digit", hour: "2-digit", minute: "2-digit"});
const money = d => Object.entries(d || {}).filter(([, v]) => v).map(([c, v]) => `${Math.round(v).toLocaleString("ru-RU")} ${c}`).join(", ") || "—";
const statCard = (t, v, note) => `<div><span class="micro">${t}</span><b>${v}</b>${note ? `<small>${note}</small>` : ""}</div>`;
async function loadStreams() {
  let r;
  try { r = await api("/pro/streams?days=" + $("ss-days").value); }
  catch (e) { $("ss-list").innerHTML = skelFill($("ss-list")); $("ss-total").innerHTML = SKEL_HTML; skelError("ss-list"); skelError("ss-total"); return; }
  const t = r.total;
  $("ss-total").innerHTML = statCard("Стримов", t.count, `${t.hours} ч в эфире`) + statCard("Пик зрителей", t.peak, `в среднем ${t.avg}`) +
    statCard("Сообщений в чате", t.messages.toLocaleString("ru-RU")) + statCard("Новых фолловеров", t.follows) +
    statCard("Подписок", t.subs, `битов: ${t.bits.toLocaleString("ru-RU")}`) + statCard("Донаты", money(t.donations), `заказов музыки: ${t.orders}`);
  $("ss-list").innerHTML = r.streams.map(s => `<tr class="u-cur-pointer" onclick="showStream('${esc(s.id)}')">
    <td>${dt(s.started)}</td><td class="ellipsis u-maxw-260px" title="${esc(s.title)}" data-noi18n>${esc(s.title || "—")}<div class="small muted">${esc(s.category)}</div></td>
    <td>${fmt(s.duration)}</td><td>${s.peak}</td><td>${s.avg}</td><td>${s.messages}</td><td>${s.chatters}</td><td>${s.follows}</td>
    <td>${s.subs}</td><td>${s.bits}</td><td>${money(s.donations)}</td><td>${s.orders}</td></tr>`).join("")
    || `<tr><td colspan="12">${emptyBox("За этот период стримов нет", "Статистика появится после первого эфира с запущенной программой.")}</td></tr>`;
  const ls = r.streams.slice(0, 14).reverse();
  $("ss-chart-card").classList.toggle("hidden", ls.length < 2);
  if (ls.length >= 2) $("ss-chart").innerHTML = vbars(ls.map(x => x.avg), ls.map(x => new Date(x.started * 1000).toLocaleDateString("ru-RU", {day: "2-digit", month: "2-digit"})));
}
function viewersChart(points) {
  if (points.length < 2) return '<div class="muted small">Замеров зрителей пока мало для графика</div>';
  const W = 900, H = 220, L = 44, R = 12, T = 14, B = 26;
  const t0 = points[0][0], t1 = points[points.length - 1][0], max = Math.max(1, ...points.map(p => p[1]));
  const X = t => L + (t - t0) / Math.max(1, t1 - t0) * (W - L - R), Y = v => T + (1 - v / max) * (H - T - B);
  const path = points.map((p, i) => (i ? "L" : "M") + X(p[0]).toFixed(1) + " " + Y(p[1]).toFixed(1)).join(" ");
  const area = path + ` L${X(t1).toFixed(1)} ${H - B} L${L} ${H - B} Z`;
  const ticks = [0, .25, .5, .75, 1].map(k => Math.round(max * k));
  const hh = t => new Date(t * 1000).toLocaleTimeString("ru-RU", {hour: "2-digit", minute: "2-digit"});
  return `<svg viewBox="0 0 ${W} ${H}" class="u-w-100 u-h-auto">
    ${ticks.map(v => `<line x1="${L}" x2="${W - R}" y1="${Y(v)}" y2="${Y(v)}" stroke="var(--line)"/><text x="${L - 6}" y="${Y(v) + 4}" text-anchor="end" font-size="11" fill="var(--muted)">${v}</text>`).join("")}
    <path d="${area}" fill="var(--accent)" fill-opacity=".15"/><path d="${path}" fill="none" stroke="var(--accent)" stroke-width="2"/>
    <text x="${L}" y="${H - 6}" font-size="11" fill="var(--muted)">${hh(t0)}</text><text x="${W - R}" y="${H - 6}" text-anchor="end" font-size="11" fill="var(--muted)">${hh(t1)}</text></svg>`;
}
async function announceTest(target) {
  try { const r = await api("/announce/test", {target}); toast(r.message); } catch (e) {}
}
async function streamSummary(id) {
  let r; try { r = await api("/stream-summary/" + encodeURIComponent(id)); } catch (e) { return; }
  SUMMARY_ID = id;
  $("modal-body").innerHTML = `<h3 class="u-mt-0">Итоги стрима</h3>
    <textarea id="sum-text" rows="16" class="u-w-100 u-fs-base">${esc(r.text)}</textarea>
    <div class="row u-mt-3 u-fw-wrap"><button class="primary" onclick="copy($('sum-text').value);toast('Итоги скопированы')">Скопировать</button>
      <button onclick="sendSummary('telegram')">Отправить в Telegram</button><button onclick="sendSummary('discord')">Отправить в Discord</button>
      <span class="grow"></span><button onclick="closeModal()">Закрыть</button></div>
    <div class="small muted u-mt-2">Текст можно поправить перед копированием. В Telegram и Discord уходит исходный вариант.</div>`;
  const line = !DEMO.on && getPath(S, "ui.thanks_report") !== false ? thanksLine(r.thanks) : "";
  if (line && SUPPORT_URL) $("modal-body").insertAdjacentHTML("beforeend", `<div class="sum-thanks" id="sum-thanks"><p data-noi18n>${esc(line)}</p>
      <a class="btn-link thanks-act" href="${esc(SUPPORT_URL)}" target="_blank" rel="noopener" aria-label="${esc(tr("Поблагодарить разработчика (откроется в браузере)"))}">${ICON.heart}<span>${tr("Поблагодарить")}</span></a>
      <button class="linkish" onclick="thanksHide()">${tr("Не показывать")}</button></div>`);
  $("modal").classList.remove("hidden");
}
let SUMMARY_ID = "";
async function sendSummary(target) {
  try { const r = await api("/stream-summary/" + encodeURIComponent(SUMMARY_ID) + "/send", {target}); toast(r.message); } catch (e) {}
}
async function showStream(id) {
  const d = await api("/pro/streams/" + encodeURIComponent(id));
  const s = d.summary;
  const evName = {technical:"Диагностика",donation: icTx("money", "Донат"), follow: icTx("heart", "Фоллов"), sub: icTx("star", "Подписка"), cheer: icTx("diamond", "Биты"), raid: icTx("rocket", "Рейд"), clip: icTx("film", "Клип")};
  $("ss-detail").innerHTML = `<div class="row"><h3 class="grow u-m-0">${esc(s.title || "Стрим")} · ${dt(s.started)}</h3>
      <button class="sm" onclick="streamSummary('${id}')">${ICON.list}<span>Итоги стрима</span></button>
      <button class="sm" onclick="$('ss-detail').classList.add('hidden')">Закрыть</button></div>
    <div class="small muted">${esc(s.category)} · ${fmt(s.duration)} · пик ${s.peak}, в среднем ${s.avg} зрителей</div>
    <h3 class="u-mt-4">Зрители</h3>${viewersChart(d.viewers)}
    <div class="row u-ai-fstart u-gap-6 u-mt-3">
      <div class="grow"><h3>Самые активные в чате</h3>${(d.top_chat || []).map((x, i) => `<div>${i + 1}. ${CreatorName.html(x[0])} <span class="muted">— ${x[1]}</span></div>`).join("") || '<span class="muted">—</span>'}</div>
      <div class="grow"><h3>Больше всех заказывали музыку</h3>${(d.top_requesters || []).map((x, i) => `<div>${i + 1}. ${CreatorName.html(x[0])} <span class="muted">— ${x[1]}</span></div>`).join("") || '<span class="muted">—</span>'}</div>
      <div class="grow"><h3>События</h3><div class="log u-maxh-220px">${(d.events || []).map(e => `<div><span class="k">${new Date(e.ts * 1000).toLocaleTimeString("ru-RU")}</span>
        ${evName[e.type] || e.type}: ${CreatorName.html(e.name,e.login)} ${e.type === "donation" ? `${e.amount} ${esc(e.currency)}` : e.type === "cheer" ? `${e.amount} bits` : e.type === "raid" ? `(${e.amount})` : e.type === "sub" && e.amount > 1 ? `×${e.amount}` : ""}</div>`).join("") || '<span class="muted">Событий нет</span>'}</div></div>
    </div>`;
  if(d.insights) streamInsights(d);
  $("ss-detail").classList.remove("hidden");
  $("ss-detail").scrollIntoView({behavior: "smooth", block: "start"});
}

// ---------- розыгрыши и игры ----------
function gvFill() {
  const g = (S.pro && S.pro.giveaway) || {};
  $("gv-prize").value = g.prize || ""; $("gv-keyword").value = g.keyword ?? "!участвую";
  $("gv-minutes").value = g.minutes ?? 0; $("gv-winners").value = g.winners ?? 1;
  $("gv-follow").checked = !!g.followers_only;
}
async function gvStart() {
  const g = await api("/pro/giveaway/start", {prize: $("gv-prize").value, keyword: $("gv-keyword").value.trim(),
    minutes: +$("gv-minutes").value, winners: +$("gv-winners").value,
    followers_only: $("gv-follow").checked});
  toast("Розыгрыш начат — объявление отправлено в чат"); renderGiveaway(g);
}
async function loadGiveaway() { try { renderGiveaway((await api("/pro/live")).giveaway); } catch (e) { skelError("gv-entries"); } }
function renderGiveaway(g) {
  const st = {idle: ["нет розыгрыша", ""], open: ["идёт приём заявок", "ok"], closed: ["приём закрыт", "warn"]}[g.status] || [g.status, ""];
  $("gv-status").textContent = st[0]; $("gv-status").className = "pill " + st[1];
  $("gv-form").classList.toggle("hidden", g.status !== "idle");
  $("gv-run").classList.toggle("hidden", g.status === "idle");
  if (g.status === "idle") { if (!$("gv-prize").value) gvFill(); return; }
  const how = `слово ${esc(g.keyword)}`;
  $("gv-info").innerHTML = `<span class="gv-ic">${ICON.gift}</span><span data-noi18n>${esc(g.prize)}</span> <span class="small muted">· ${how} · участников: ${g.count}${g.ends_in ? ` · до закрытия ${fmt(g.ends_in)}` : ""}</span>`;
  $("gv-close").classList.toggle("hidden", g.status !== "open");
  $("gv-winners-list").innerHTML = g.winners.length ? "<b>Победители:</b> " + g.winners.map(w =>
    `<span class="pill ok win-pill">${ICON.trophy}<span data-noi18n>${CreatorName.html(w.name,w.login)}</span>${w.sub ? `<span title="${tr("Подписчик")}">${ICON.star}</span>` : ""}</span> <button class="sm" onclick="api('/pro/giveaway/reroll',{login:'${esc(w.login)}'}).then(loadGiveaway)">Перевыбрать</button>`).join(" ") : "";
  $("gv-entries").innerHTML = g.entries.map(e => `<div>${CreatorName.html(e.name,e.login)}${e.sub ? ' <span class="pill">подписчик</span>' : ""}</div>`).join("") || '<span class="muted">Пока никого</span>';
}

// ---------- профили и облако ----------
function renderProfiles() {
  $("pf-list").innerHTML = PRO.profiles.map(p => `<div class="row list-item u-p-2-0">
    <b class="grow ic-tx">${p.active ? `<span class="pf-on" title="${tr("Открытый профиль")}">${ICON.check}</span>` : ""}<span>${esc(p.name)}</span>${p.active ? ' <span class="pill ok">открыт</span>' : ""}</b>
    ${p.active ? "" : `<button class="sm" onclick="pfSwitch('${esc(p.id)}','${esc(p.name)}')">Открыть</button>`}
    ${p.id && !p.active ? `<button class="sm danger" onclick="pfDelete('${esc(p.id)}')">Удалить</button>` : ""}</div>`).join("");
}
async function pfCreate() {
  const name = $("pf-name").value.trim();
  if (!name) { toast("Введите название профиля", true); return; }
  PRO.profiles = await api("/pro/profiles", {name, copy: $("pf-copy").checked});
  $("pf-name").value = ""; renderProfiles(); toast("Профиль создан — откройте его, когда нужно");
}
async function pfSwitch(id, name) {
  if (!await confirmDlg({title: `Открыть профиль «${name}»?`, text: "Программа перезапустится с настройками этого профиля.", okLabel: "Открыть и перезапустить"})) return;
  await api("/pro/profiles/switch", {name: id});
  document.body.innerHTML = '<div class="u-p-15 u-ta-center u-fs-lg">Перезапуск Beg1nnnerOS…</div>';
}
async function pfDelete(id) {
  if (!await confirmDlg({title: `Удалить профиль «${id}»?`, text: "Вместе с ним удалятся его настройки, входы и статистика. Это нельзя отменить.", okLabel: "Удалить профиль", danger: true})) return;
  PRO.profiles = await api("/pro/profiles/" + encodeURIComponent(id), undefined, "DELETE"); renderProfiles();
}
function renderCloud() {
  const c = PRO.cloud, f = c.file || {};
  $("cl-status").textContent = c.status; $("cl-status").className = "pill " + (c.status.startsWith("ошибка") ? "err" : c.status.startsWith("сохранено") ? "ok" : "");
  $("cl-found").innerHTML = (c.folders || []).length
    ? '<span class="muted">Найдено на этом ПК:</span> ' + c.folders.map(x => `<button class="sm" onclick="pickCloud('${esc(x.path.replace(/\\/g, "\\\\"))}')">${esc(x.name)}</button>`).join(" ")
    : '<span class="muted">Папки облачных дисков не найдены — укажите путь вручную</span>';
  $("cl-file").dataset.secret = ""; $("cl-file").textContent = f.exists ? `В облаке: копия от ${f.ts ? dt(f.ts) : "?"} с ПК «${f.machine || "?"}»${f.secrets ? ", с ключами" : ""}` : (f.path ? "Копии в облаке пока нет" : "");
  const offer = f.exists && f.offer;
  $("cloud-offer").classList.toggle("hidden", !offer);
  if (offer) $("cloud-offer").innerHTML = `<div class="row"><b class="grow ic-tx">${ICON.cloud}<span>В облаке есть копия профиля с компьютера «${esc(f.machine)}» от ${dt(f.ts)}. Восстановить её здесь?</span></b>
    <button class="primary sm" onclick="cloudRestore()">Восстановить</button><button class="sm" onclick="$('cloud-offer').classList.add('hidden')">Не сейчас</button></div>`;
}
function pickCloud(path) { $("cl-folder").value = path; queueSave($("cl-folder"), 100); }
async function cloudRestore() {
  const f = (PRO && PRO.cloud.file) || {};
  if (!f.exists) { toast("Копии в облаке нет", true); return; }
  if (!await confirmDlg({title: "Восстановить из облака?", text: "Настройки, команды, таймеры и алерты этого профиля заменятся копией из облака. Текущие сохранятся в резервной копии.", okLabel: "Заменить", danger: true})) return;
  let password = "";
  if (f.secrets) {
    password = await promptDlg({title: "Пароль копии", text: "В копии есть ключи и входы. Введите пароль копии или оставьте поле пустым, чтобы не переносить их.", password: true, okLabel: "Продолжить"});
    if (password === null) return;
  }
  await api("/pro/cloud/restore", {password});
  await api("/pro/restart", {});
  document.body.innerHTML = '<div class="u-p-15 u-ta-center u-fs-lg">Перезапуск Beg1nnnerOS…</div>';
}

// обновление состояния, пока открыт раздел «Дополнительно»
setInterval(async () => {
  if ($("p-pro").classList.contains("hidden")) return;
  const tab = document.querySelector('#p-pro .tabs button.on')?.dataset.t;
  if (tab !== "give") return;
  try {
    const L = await api("/pro/live");
    renderGiveaway(L.giveaway);
  } catch (e) {}
}, 2000);
// при запуске: предложение восстановить облачную копию
setTimeout(() => loadPro().then(() => {
  if (PRO && PRO.cloud.file && PRO.cloud.file.offer) toast("В облаке есть копия профиля с другого компьютера — см. «Дополнительно» → «Профили и облако»");
}), 2500);

// ================= ОПРОСЫ И ПРОГНОЗЫ =================
let VT = null, VT_T = null, VT_PICK = "", VT_BUSY = false;
const VT_HIDE = new Set();   // скрытые итоги (только в этой вкладке)
function vtOpen() {
  $("vt-url").textContent = base() + "/votes";
  if (!$("vt-popts").children.length) { vtSetOpts("vt-popts", ["", ""], 5); vtSetOpts("vt-ropts", ["Да", "Нет"], 10); }
  vtLoad(true);
  clearInterval(VT_T);
  VT_T = setInterval(() => { if ($("p-votes").classList.contains("hidden")) { clearInterval(VT_T); VT_T = null; return; } vtLoad(); }, 2000);
}
async function vtLoad(refresh) {
  try { VT = refresh ? await api("/votes/refresh", {}) : await api("/votes"); } catch (e) { return; }
  vtRender();
}
function vtSetOpts(box, vals, max) {
  const el = $(box); el.dataset.max = max;
  el.innerHTML = vals.map((v, i) => vtOptRow(box, v, i)).join("");
  vtOptBtn(box);
}
function vtOptRow(box, v, i) {
  return `<div class="vt-opt"><span class="n">${i + 1}</span><input maxlength="25" value="${esc(v)}" placeholder="Вариант ${i + 1}">
    <button class="ib" title="Убрать" aria-label="Убрать вариант" onclick="vtDelOpt('${box}',this)">${ICON.x}</button></div>`;
}
function vtOptBtn(box) {
  const el = $(box), n = el.querySelectorAll(".vt-opt").length, max = +el.dataset.max;
  el.querySelectorAll(".vt-add").forEach(x => x.remove());
  el.querySelectorAll(".vt-opt .n").forEach((x, i) => x.textContent = i + 1);
  if (n < max) el.insertAdjacentHTML("beforeend", `<button class="sm vt-add u-as-fstart" onclick="vtAddOpt('${box}')">+ вариант</button>`);
}
function vtAddOpt(box) {
  const el = $(box), n = el.querySelectorAll(".vt-opt").length;
  el.querySelector(".vt-add").insertAdjacentHTML("beforebegin", vtOptRow(box, "", n));
  vtOptBtn(box); el.querySelectorAll(".vt-opt input")[n].focus();
}
function vtDelOpt(box, b) {
  if ($(box).querySelectorAll(".vt-opt").length <= 2) { b.parentElement.querySelector("input").value = ""; return; }
  b.parentElement.remove(); vtOptBtn(box);
}
const vtVals = box => [...$(box).querySelectorAll(".vt-opt input")].map(i => i.value.trim()).filter(Boolean);
function vtCount() {
  $("vt-pq-n").textContent = $("vt-pq").value.length ? `${$("vt-pq").value.length}/60` : "";
  $("vt-rq-n").textContent = $("vt-rq").value.length ? `${$("vt-rq").value.length}/45` : "";
}
function vtSelect(id, v) { const el = $(id); if (![...el.options].some(o => o.value == v)) el.insertAdjacentHTML("beforeend", `<option value="${v}">${v} сек</option>`); el.value = v; }
function vtUseTpl(kind, i) {
  const t = (kind === "poll" ? VT.templates.polls : VT.templates.predictions)[i]; if (!t) return;
  if (kind === "poll") { $("vt-pq").value = t.title; vtSetOpts("vt-popts", t.choices.length >= 2 ? t.choices : [...t.choices, ""], 5); vtSelect("vt-pdur", t.duration || 120); }
  else { $("vt-rq").value = t.title; vtSetOpts("vt-ropts", t.outcomes.length >= 2 ? t.outcomes : [...t.outcomes, ""], 10); vtSelect("vt-rwin", t.window || 120); }
  vtCount();
}
async function vtSaveTpl(kind) {
  const poll = kind === "poll", title = $(poll ? "vt-pq" : "vt-rq").value.trim(), opts = vtVals(poll ? "vt-popts" : "vt-ropts");
  if (!title || opts.length < 2) return toast("Заполните вопрос и минимум 2 варианта", true);
  const list = [...(poll ? VT.templates.polls : VT.templates.predictions)].filter(t => t.title !== title);
  list.unshift(poll ? {title, choices: opts, duration: +$("vt-pdur").value} : {title, outcomes: opts, window: +$("vt-rwin").value});
  await api("/votes/templates", {kind, list}); toast("Шаблон сохранён"); vtLoad();
}
async function vtDelTpl(kind, i, ev) {
  ev.stopPropagation();
  const list = [...(kind === "poll" ? VT.templates.polls : VT.templates.predictions)]; list.splice(i, 1);
  await api("/votes/templates", {kind, list}); vtLoad();
}
async function vtDo(path, body, btn) {
  if (VT_BUSY) return; VT_BUSY = true; if (btn) btn.disabled = true;
  try { const r = await api(path, body || {}); if (r && r.message) toast(r.message); VT_PICK = ""; await vtLoad(); }
  catch (e) {} finally { VT_BUSY = false; if (btn) btn.disabled = false; }
}
function vtStartPoll() {
  vtDo("/votes/poll/start", {title: $("vt-pq").value, choices: vtVals("vt-popts"), duration: +$("vt-pdur").value,
    points: $("vt-ppts").checked, points_per_vote: +$("vt-pptsn").value}, $("vt-pstart"));
}
function vtStartPred() { vtDo("/votes/prediction/start", {title: $("vt-rq").value, outcomes: vtVals("vt-ropts"), window: +$("vt-rwin").value}, $("vt-rstart")); }
async function vtResolve(btn) {
  if (!VT_PICK) return toast("Нажмите на исход-победитель в списке выше", true);
  const o = VT.prediction.outcomes.find(x => x.id === VT_PICK);
  if (!await confirmDlg({title: `Победил исход «${o ? o.title : "?"}»?`, text: "Баллы будут выплачены тем, кто на него поставил. Отменить нельзя.", okLabel: "Выплатить баллы"})) return;
  vtDo("/votes/prediction/resolve", {outcome_id: VT_PICK}, btn);
}
function vtLeft(t) {
  const s = Math.max(0, Math.round(t - Date.now() / 1000));
  return s >= 60 ? `${Math.floor(s / 60)}:${String(s % 60).padStart(2, "0")}` : `${s} с`;
}
const vtNum = n => Math.round(n).toLocaleString("ru-RU");
function vtRender() {
  const v = VT; if (!v) return;
  const warn = [];
  if (!v.ready) warn.push(`Сначала войдите в Twitch — <a href="#" onclick="go('settings');return false">Настройки → Подключения</a>.`);
  else if (!v.scopes.polls || !v.scopes.predictions)
    warn.push(`Нужны новые права Twitch для опросов и прогнозов. <button class="sm" onclick="twLogin('streamer')">Войти в Twitch заново</button>`);
  [v.poll_error, v.prediction_error].filter(Boolean).forEach(e => warn.push(esc(e)));
  $("vt-warn").innerHTML = warn.map(w => `<div class="notice warn">${ICON.alert}<div>${w}</div></div>`).join("");
  const tpl = (kind, list) => list.map((t, i) => `<button class="vt-tpl" onclick="vtUseTpl('${kind}',${i})" title="${esc((t.choices || t.outcomes || []).join(" / "))}">${esc(t.title)}
    <span class="tpl-x" role="button" tabindex="0" aria-label="Удалить шаблон" onclick="vtDelTpl('${kind}',${i},event)" onkeydown="if(event.key==='Enter'){vtDelTpl('${kind}',${i},event)}" title="Удалить шаблон">${ICON.x}</span></button>`).join("") || `<span class="muted small">нет — заполните форму и нажмите «Сохранить как шаблон»</span>`;
  $("vt-poll-tpls").innerHTML = tpl("poll", v.templates.polls);
  $("vt-pred-tpls").innerHTML = tpl("prediction", v.templates.predictions);

  // опрос
  const p = v.poll && !VT_HIDE.has(v.poll.id) ? v.poll : null;
  $("vt-poll-form").classList.toggle("hidden", !!(p && p.active));
  if (!p) $("vt-poll-live").innerHTML = "";
  else {
    const max = Math.max(...p.choices.map(c => c.votes));
    const st = p.active ? `<span class="vt-st on">идёт · осталось ${vtLeft(p.ends)}</span>` : `<span class="vt-st">${p.status === "TERMINATED" ? "завершён досрочно" : "завершён"}</span>`;
    $("vt-poll-live").innerHTML = `<div class="vt-live"><h4>${esc(p.title)} ${st}</h4>
      <div class="muted small">${p.total} ${p.total % 10 === 1 && p.total % 100 !== 11 ? "голос" : "голосов"}${p.points ? ` · доп. голос за ${vtNum(p.points_per_vote)} баллов` : ""}</div>
      ${p.choices.map(c => `<div class="vt-row ${!p.active && c.votes === max && max > 0 ? "win" : ""}"><div class="t"><span>${!p.active && c.votes === max && max > 0 ? ICON.trophy : ""}<span data-noi18n>${esc(c.title)}</span></span><b class="num">${c.pct}% · ${c.votes}</b></div>
        <div class="vt-bar"><i style="width:${c.pct}%"></i></div></div>`).join("")}
      <div class="vt-acts">${p.active ? `<button class="danger" onclick="confirmDlg({title:'Завершить опрос досрочно?',text:'Голосование остановится сейчас, итог будет подведён по уже отданным голосам.',okLabel:'Завершить',danger:1}).then(ok=>ok&&vtDo('/votes/poll/end',{},this))">${ICON.stop}<span>Завершить сейчас</span></button>`
        : `<button class="sm" onclick="VT_HIDE.add('${p.id}');vtRender()">Скрыть результат</button>`}</div></div>`;
  }

  // прогноз
  const r = v.prediction && !VT_HIDE.has(v.prediction.id) ? v.prediction : null, live = r && (r.active || r.locked);
  $("vt-pred-form").classList.toggle("hidden", !!live);
  if (!r) { $("vt-pred-live").innerHTML = ""; return; }
  if (VT_PICK && !r.outcomes.some(o => o.id === VT_PICK)) VT_PICK = "";
  const st = r.active ? `<span class="vt-st on">ставки · ${vtLeft(r.locks)}</span>` : r.locked ? `<span class="vt-st lock">ставки закрыты</span>`
    : `<span class="vt-st">${r.status === "CANCELED" ? "отменён" : "завершён"}</span>`;
  $("vt-pred-live").innerHTML = `<div class="vt-live"><h4>${esc(r.title)} ${st}</h4>
    <div class="muted small">${r.total_users} участн. · ${vtNum(r.total_points)} баллов в банке${live ? " · нажмите на исход, чтобы выбрать победителя" : ""}</div>
    ${r.outcomes.map(o => `<div class="vt-row ${live ? "pick" : ""} ${o.id === VT_PICK ? "sel" : ""} ${r.winner === o.id ? "win" : ""}" ${live ? `onclick="VT_PICK='${o.id}';vtRender()"` : ""}>
      <div class="t"><span>${r.winner === o.id ? ICON.trophy : ""}<span data-noi18n>${esc(o.title)}</span></span><b class="num">${o.pct}% · ${vtNum(o.points)} <span class="coin" title="${tr("баллов")}">${ICON.coin}</span> · ${o.users} чел.${o.ratio ? ` · 1:${o.ratio}` : ""}</b></div>
      <div class="vt-bar"><i style="width:${o.pct}%;background:${o.color === "pink" ? "#f472b6" : o.color === "blue" ? "#60a5fa" : "var(--accent)"}"></i></div>
      ${o.top.length ? `<div class="muted small u-mt-3px">топ: ${o.top.map(t => `${esc(t.name)} ${vtNum(t.points)}`).join(", ")}</div>` : ""}</div>`).join("")}
    <div class="vt-acts">${live ? `
      ${r.active ? `<button onclick="vtDo('/votes/prediction/lock',{},this)">${ICON.lock}<span>Закрыть ставки</span></button>` : ""}
      <button class="primary" onclick="vtResolve(this)">${ICON.trophy}<span>Выбрать победителя</span></button>
      <button class="danger" onclick="confirmDlg({title:'Отменить прогноз?',text:'Все поставленные баллы вернутся зрителям.',okLabel:'Отменить прогноз',cancelLabel:'Не отменять',danger:1}).then(ok=>ok&&vtDo('/votes/prediction/cancel',{},this))">Отменить и вернуть баллы</button>`
      : `<button class="sm" onclick="VT_HIDE.add('${r.id}');vtRender()">Скрыть результат</button>`}</div></div>`;
}

// ================= МОДЕРАЦИЯ =================
function modActs() {
  document.querySelectorAll('#p-chat [data-tab="mod"] .mod-rule').forEach(r => {
    const sel = r.querySelector('select'), to = r.querySelector('.mod-to'), on = r.querySelector('.mr-h input');
    if (sel && to) to.classList.toggle("dim", sel.value !== "timeout");
    if (on) r.classList.toggle("off", !on.checked);
  });
  modHead();
}
function modHead() {
  const on = document.querySelector('[data-s="mod.enabled"]'); if (!on || !$("mod-title")) return;
  $("mod-title").textContent = on.checked ? "Фильтр спама и ссылок работает" : "Фильтр спама и ссылок выключен";
  document.querySelector(".mod-hero").classList.toggle("off", !on.checked);
}
document.addEventListener("change", e => { if (e.target.closest && e.target.closest('#p-chat [data-tab="mod"]')) modActs(); });
async function modTest() {
  const t = $("mod-test").value.trim(); if (!t) return;
  const r = await api("/mod/test", {text: t});
  $("mod-test-out").innerHTML = `<div class="mt-res ${r.ok ? "ok" : "bad"}"><svg class="ic" aria-hidden="true" width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8"><path d="M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z"/></svg><span>${esc(r.message)}</span></div>`;
}
async function modUnban(id, btn) {
  btn.disabled = true;
  try { const r = await api("/mod/unban", {user_id: id}); toast(r.message); btn.innerHTML = icTx("check", tr("снят")); } catch (e) { btn.disabled = false; }
}
// ---------- заявки на разбан и подозрительные аккаунты ----------
const ago = ts => { const s = Math.max(0, Date.now() / 1000 - ts); return s < 60 ? tr("только что") : s < 3600 ? `${Math.round(s / 60)} ${tr("мин назад")}` : `${Math.round(s / 3600)} ${tr("ч назад")}`; };
async function loadUnbanReq(refresh) {
  let r; try { r = await api("/mod/unban-requests" + (refresh ? "?refresh=1" : "")); } catch (e) { skelError("ur-list"); return; }
  $("ur-warn").innerHTML = !r.ready ? `<div class="notice warn">${ICON.alert}<div>${tr("Сначала войдите в Twitch.")}</div></div>`
    : !r.scope ? `<div class="notice warn">${ICON.alert}<div>${tr("Чтобы видеть и рассматривать заявки, нужны новые права Twitch.")} <button class="sm" onclick="twLogin('streamer')">${tr("Войти в Twitch заново")}</button></div></div>`
    : r.error ? `<div class="notice err">${ICON.alert}<div>${esc(r.error)}</div></div>` : "";
  $("ur-n").textContent = r.items.length || "";
  $("ur-list").innerHTML = r.items.map(i => `<div class="mod-it ur-it" data-id="${esc(i.id)}">
      <span class="tm">${new Date(i.created_at).toLocaleDateString("ru-RU", {day: "2-digit", month: "2-digit"})}</span>
      <div class="bd"><div><b data-noi18n>${CreatorName.html(i.name,i.login)}</b></div><div class="tx" data-noi18n>${esc(i.text) || `<span class="muted">${tr("без текста")}</span>`}</div></div>
      <div class="mod-act"><button class="sm" onclick="resolveUnban('${esc(i.id)}',true)">${tr("Разбанить")}</button><button class="sm quiet" onclick="resolveUnban('${esc(i.id)}',false)">${tr("Отклонить")}</button></div></div>`).join("")
    || (r.ready && r.scope && !r.error ? emptyBox(tr("Заявок нет"), tr("Когда забаненный зритель попросит разбан на Twitch, заявка появится здесь.")) : "");
}
async function resolveUnban(id, approve) {
  const ok = approve ? true : await confirmDlg({title: "Отклонить заявку?", text: "Зритель останется забаненным. Twitch сообщит ему об отказе.", okLabel: "Отклонить", danger: true});
  if (!ok) return;
  const r = await api("/mod/unban-requests/resolve", {id, approve}); toast(r.message); loadUnbanReq();
}
async function loadSuspicious() {
  let r; try { r = await api("/mod/suspicious"); } catch (e) { skelError("sus-list"); return; }
  $("sus-warn").innerHTML = ST && ST.ready && ST.ready.streamer && ST.ready.streamer.ok && !r.scope
    ? `<div class="notice warn">${ICON.alert}<div>${tr("Отметки Twitch о подозрительных аккаунтах приходят только с новыми правами.")} <button class="sm" onclick="twLogin('streamer')">${tr("Войти в Twitch заново")}</button></div></div>` : "";
  $("sus-n").textContent = r.items.length || "";
  $("sus-list").innerHTML = r.items.map(i => `<div class="mod-it">
      <span class="tm">${ago(i.ts)}</span>
      <div class="bd"><div><b data-noi18n>${CreatorName.html(i.name,i.login)}</b> <span class="pill ${i.source === "twitch" ? "err" : "warn"}">${esc(i.reason)}</span>${i.count > 1 ? ` <span class="muted small">×${i.count}</span>` : ""}</div>
        <div class="tx" data-noi18n>${esc(i.text)}</div></div>
      <div class="mod-act"><button class="sm" onclick="susAct('${esc(i.user_id)}','timeout')">${tr("Таймаут 10 мин")}</button><button class="sm danger" onclick="susAct('${esc(i.user_id)}','ban')">${tr("Бан")}</button><button class="ib" title="${tr("Всё в порядке — убрать")}" aria-label="${tr("Всё в порядке — убрать из списка")}" onclick="susAct('${esc(i.user_id)}','dismiss')">${ICON.check}</button></div></div>`).join("")
    || emptyBox(tr("Подозрительных аккаунтов нет"), tr("Здесь появятся отмеченные Twitch зрители и совсем новые аккаунты, когда они напишут в чат."));
}
async function susAct(user_id, action) {
  if (action === "ban" && !await confirmDlg({title: "Забанить зрителя?", text: "Бан навсегда на вашем канале. Снять его можно на Twitch или здесь, если зритель подаст заявку на разбан.", okLabel: "Забанить", danger: true})) return;
  const r = await api("/mod/suspicious/act", {user_id, action}); toast(r.message); loadSuspicious();
}
// пока открыта «Модерация» — подтягиваем новые заявки и подозрительные аккаунты
setInterval(() => { const t = document.querySelector('#p-chat [data-tab="mod"]'); if (t && !t.classList.contains("hidden") && t.offsetParent) { loadUnbanReq(); loadSuspicious(); } }, 15000);
async function loadMod() {
  loadUnbanReq(); loadSuspicious();
  let m; try { m = await api("/mod"); } catch (e) { skelError("mod-list"); return; }
  $("mod-warn").innerHTML = !m.ready ? `<div class="notice warn">${ICON.alert}<div>Сначала войдите в Twitch.</div></div>`
    : !m.scopes ? `<div class="notice warn">${ICON.alert}<div>Чтобы удалять сообщения и давать таймауты, программе нужны права модератора. <button class="sm" onclick="twLogin('streamer')">Войти в Twitch заново</button></div></div>` : "";
  $("mod-count").textContent = m.count ? `Срабатываний сегодня: ${m.count}` : "Сегодня нарушений не было";
  $("mod-list").innerHTML = m.items.map(i => {
    const d = new Date(i.ts * 1000);
    return `<div class="mod-it"><span class="tm">${d.toLocaleTimeString("ru-RU", {hour: "2-digit", minute: "2-digit"})}</span>
      <div class="bd"><div><b data-noi18n>${CreatorName.html(i.user,i.login)}</b> <span class="muted">· ${esc(i.rule)}${i.detail ? " · " + esc(i.detail) : ""}</span>
        ${i.ok ? "" : `<span class="small u-c-err u-ml-2">не получилось: ${esc(i.error)}</span>`}</div>
        <div class="tx" data-noi18n>${esc(i.text)}</div></div>
      <div class="mod-act"><span class="mod-tag ${i.action}">${esc(i.action_title)}</span>${i.action === "timeout" && i.ok ? `<button class="sm" onclick="modUnban('${esc(i.user_id)}',this)">Снять</button>` : ""}</div></div>`;
  }).join("") || emptyBox("Нарушений пока нет", "Здесь появятся удалённые сообщения, таймауты и предупреждения этого запуска программы.");
}

// ================= ИМПОРТ КОМАНД =================
let IMP = {src: "nightbot", items: []};
const IMP_SRC = {nightbot: "Nightbot", streamelements: "StreamElements", moobot: "moo.bot", text: "Вставить текстом"};
function openImport() {
  const login = (ST && ST.ready && ST.ready.streamer && ST.ready.streamer.login) || "";
  modal(`<h3 class="u-mt-0">Импорт своих команд из другого бота</h3>
    <div class="muted small">Программа возьмёт публичный список команд канала (тот, что виден зрителям по !commands), переведёт переменные в формат Beg1nnnerOS и покажет, что добавится. Ничего не добавится без вашего подтверждения.</div>
    <div class="imp-src">${Object.entries(IMP_SRC).map(([k, t]) => `<button class="sm ${k === IMP.src ? "on" : ""}" onclick="impSrc('${k}')">${t}</button>`).join("")}</div>
    <div id="imp-in"></div>
    <div id="imp-out"></div>
    <div class="row u-jc-fend u-mt-3"><button onclick="closeModal()">Закрыть</button>
      <button class="primary hidden" id="imp-go" onclick="impGo()"></button></div>`);
  impSrc(IMP.src, login);
}
function impSrc(k, login) {
  IMP.src = k; IMP.items = [];
  document.querySelectorAll(".imp-src button").forEach(b => b.classList.toggle("on", b.textContent === IMP_SRC[k]));
  const prev = $("imp-ch") ? $("imp-ch").value : (login || "");
  $("imp-in").innerHTML = k === "text"
    ? `<label class="f"><span>По одной команде в строке: «!команда ответ». Подойдёт список из любого бота (Streamlabs, Fossabot и других) — переменные Nightbot и StreamElements переведутся сами.</span>
        <textarea id="imp-text" rows="7" placeholder="!discord Наш дискорд: https://discord.gg/...&#10;!вк Группа ВК: https://vk.com/...&#10;!обнять $(user) обнимает $(touser) 🤗"></textarea></label>
       <div class="row u-mt-2"><button onclick="impFetch()">Разобрать</button></div>`
    : `<div class="row"><label class="f grow"><span>Ник канала на Twitch (или ссылка на страницу команд)</span><input id="imp-ch" value="${esc(prev)}" placeholder="beg1nnner" onkeydown="if(event.key==='Enter')impFetch()"></label>
        <button id="imp-load" class="u-mt-4" onclick="impFetch()">Загрузить команды</button></div>
       <div class="muted small">${k === "nightbot" ? "Команды, скрытые в Nightbot от публичного списка, не попадут — их можно вставить текстом."
         : k === "streamelements" ? "Попадут команды, не скрытые от публичной страницы StreamElements. Скрытые можно вставить текстом."
         : "moo.bot показывает публично только команды для всех зрителей. Динамические теги moo.bot (игра, счётчики) проверьте после импорта."}</div>`;
  $("imp-out").innerHTML = ""; $("imp-go").classList.add("hidden");
}
async function impFetch() {
  const body = IMP.src === "text" ? {source: "text", text: $("imp-text").value} : {source: IMP.src, channel: $("imp-ch").value};
  const btn = $("imp-load"); if (btn) { btn.disabled = true; btn.textContent = "Загружаю…"; }
  try { const r = await api("/commands/import/fetch", body); IMP.items = r.items; impRender(); }
  catch (e) { $("imp-out").innerHTML = ""; }
  finally { if (btn) { btn.disabled = false; btn.textContent = "Загрузить команды"; } }
}
function impRender() {
  const it = IMP.items;
  if (!it.length) { $("imp-out").innerHTML = `<div class="muted u-mt-3">Публичных команд не найдено.</div>`; $("imp-go").classList.add("hidden"); return; }
  it.forEach(x => { if (x.sel === undefined) x.sel = x.status === "new"; });
  const ok = it.filter(x => x.status === "new").length;
  $("imp-out").innerHTML = `<div class="row u-mt-3"><span class="grow small">Найдено ${it.length}, можно добавить ${ok}${it.length - ok ? `, пропускаются ${it.length - ok} (уже есть или не подходят)` : ""}</span>
      <button class="sm" onclick="IMP.items.forEach(x=>x.sel=x.status==='new');impRender()">Выбрать все</button><button class="sm" onclick="IMP.items.forEach(x=>x.sel=false);impRender()">Снять все</button></div>
    <div class="imp-list">${it.map((x, i) => `<div class="imp-it ${x.status !== "new" ? "off" : ""}">
      <input type="checkbox" ${x.sel ? "checked" : ""} ${x.status !== "new" ? "disabled" : ""} onchange="IMP.items[${i}].sel=this.checked;impBtn()">
      <div class="bd"><b>${esc(x.name)}</b>${x.aliases.length ? ` <span class="muted small">${esc(x.aliases.join(" "))}</span>` : ""}
        <span class="imp-tag">${esc(ACCESS[x.access] || x.access)}</span>${x.cooldown ? `<span class="imp-tag">кулдаун ${x.cooldown} с</span>` : ""}
        ${x.status !== "new" ? `<span class="imp-tag u-c-err">${esc(x.reason)}</span>` : ""}
        <div class="rs">${esc(x.response)}</div>
        ${x.warnings.map(w => `<div class="imp-w">${ICON.alert}<span>${esc(w)}</span></div>`).join("")}
        ${x.original && x.original !== x.response ? `<details class="small muted"><summary class="u-cur-pointer">как было</summary><code class="u-ws-pre-wrap">${esc(x.original)}</code></details>` : ""}
      </div></div>`).join("")}</div>`;
  impBtn();
}
function impBtn() {
  const n = IMP.items.filter(x => x.sel).length, b = $("imp-go");
  b.classList.toggle("hidden", !IMP.items.length); b.disabled = !n; b.textContent = n ? `Добавить ${n} ${n % 10 === 1 && n % 100 !== 11 ? "команду" : n % 10 >= 2 && n % 10 <= 4 && (n % 100 < 10 || n % 100 >= 20) ? "команды" : "команд"}` : "Ничего не выбрано";
}
async function impGo() {
  const items = IMP.items.filter(x => x.sel);
  $("imp-go").disabled = true;
  try {
    const r = await api("/commands/import", {items});
    toast(`Добавлено команд: ${r.added}` + (r.errors.length ? `, не получилось: ${r.errors.length}` : ""));
    if (r.errors.length) $("imp-out").insertAdjacentHTML("afterbegin", `<div class="card hl small u-mt-3">${r.errors.map(esc).join("<br>")}</div>`);
    else closeModal();
    loadCommands();
  } catch (e) { $("imp-go").disabled = false; }
}

// ================= СУБТИТРЫ =================
let CAP = null, CAP_T = null;
async function capOpen() {
  $("cap-url").textContent = base() + "/captions";
  try {
    const d = await api("/captions/devices");
    const cur = getPath(S, "captions.device") || "";
    $("cap-dev").innerHTML = '<option value="">Микрофон по умолчанию</option>' + d.items.map(x => `<option value="${esc(x.id)}">${esc(x.id)}</option>`).join("");
    $("cap-dev").value = cur;
  } catch (e) {}
  capPreview();
  await capLoad();
  clearInterval(CAP_T);
  CAP_T = setInterval(() => { if ($("p-captions").classList.contains("hidden")) { clearInterval(CAP_T); CAP_T = null; return; } capLoad(); }, 700);
}
function capPreview() {
  const st = document.querySelector('[data-s="captions.style"]').value || "classic";
  const fs = document.querySelector('[data-s="captions.font_size"]').value || 30;
  $("cap-prev").src = `/captions?preview=1&style=${st}&size=${Math.round(fs / 2)}&show=${document.querySelector('[data-s="captions.show"]').value || "both"}`;
}
async function capLoad() { try { CAP = await api("/captions?full=1"); } catch (e) { return; } capRender(); }
function capRender() {
  const c = CAP; if (!c) return;
  const eng = c.engine;
  $("cap-status").textContent = c.status;
  $("cap-status").className = "pill " + (c.running ? "ok" : c.status.startsWith("ошибка") || c.status.startsWith("микрофон") ? "err" : "");
  $("cap-level").style.width = Math.round((c.level || 0) * 100) + "%";
  $("cap-accel").innerHTML = (c.accel ? `Сейчас работает на: <b>${esc(c.accel)}</b>` + (c.speed ? ` · быстрее реального времени в <b>${c.speed}</b> раз` : "") : "")
    + (c.restart_needed ? `<div class="warn ic-tx u-mt-1">${ICON.alert}<span>Смена ускорения заработает после перезапуска программы</span></div>` : "");
  if (c.speech) { MODELS = c.speech; spRenderAll(); }
  const ln = (c.lines || []).slice(-3);
  $("cap-live").innerHTML = ln.map(l => `<div>${esc(l.text)}${l.en ? ` <span class="muted">— ${esc(l.en)}</span>` : ""}</div>`).join("")
    + (c.partial ? `<div class="muted"><i>${esc(c.partial)}</i></div>` : "") || '<span class="muted">пока тишина</span>';
  vcRender(c);
}

async function showPassport(login){
  if(DEMO.on)return;
  await api("/passport-show",{login:login.trim()});
  toast("Карточка доступна в источнике /passport на 12 секунд");
}
function streamInsights({summary:s,insights:i,events}) {
  const box=document.createElement("section");
  const mins=new Map(i.minutes);
  const length=Math.min(10080,Math.max(1,Math.ceil(s.duration/60),(i.minutes.at(-1)?.[0]??0)+1));
  const points=Array.from({length},(_,m)=>[s.started+m*60,mins.get(m)||0]);
  const peaks=i.minutes.slice().sort((a,b)=>b[1]-a[1]).slice(0,5);
  const top=rows=>rows.map(([name,n])=>esc(name)+" × "+n).join(" · ")||"—";
  const delta=i.previous?["messages","chatters","peak"].map(k=>{
    const change=s[k]-i.previous[k];return (change>0?"+":"")+change;
  }):null;
  const timeline=[
    ...events.map(e=>[e.ts,e.type==="technical"?e.name+" · "+e.amount:e.type+" · "+e.name]),
    ...i.tracks.map(([ts,title])=>[ts,"♫ "+title]),
    ...peaks.map(([m,n])=>[s.started+m*60,"Чат · "+n+" сообщ./мин"])
  ].sort((a,b)=>a[0]-b[0]);
  box.innerHTML=`<h3>Сообщения в минуту</h3>${points.length>1?viewersChart(points):points[0][1]}
    <div>Пики чата · ${peaks.map(([m,n])=>fmt(m*60)+" ("+n+")").join(", ")||"—"}</div>
    <div>Команды в чате · ${top(i.commands)}</div>
    <div>Исполнители по заголовкам · ${top(i.artists)}</div>
    <div>${delta?"К предыдущему эфиру · сообщения "+delta[0]+", участники чата "+delta[1]+", пик зрителей "+delta[2]:""}</div>
    <details><summary>Хронология эфира</summary><div class="log u-maxh-220px">
    ${timeline.map(([ts,label])=>"<div>"+fmt(Math.max(0,Math.floor(ts-s.started)))+" · "+esc(label)+"</div>").join("")}</div></details>
    <button class="sm">Сохранить график PNG</button>
    <a class="btn-link" href="/api/recap/${encodeURIComponent(s.id)}" download>Stream Recap · PNG</a>
    <h3>Stream Passport</h3><form class="row"><input placeholder="Логин Twitch" maxlength="26" required>
    <button class="sm">Открыть</button></form><div class="row u-fw-wrap"></div><div></div>`;
  $("ss-detail").append(box);
  box.querySelector("button").onclick=()=>saveStreamCard(s,points,peaks);
  const form=box.querySelector("form"),input=form.querySelector("input"),out=box.lastElementChild;
  let seq=0;
  form.onsubmit=async e=>{
    e.preventDefault();
    const id=++seq;
    out.textContent="…";
    try {
      const p=await api("/passport/"+encodeURIComponent(input.value.trim().replace(/^@/,"")));
      if(id!==seq)return;
      out.textContent="@"+p.login+" · "+(p.first?"Первое сообщение "+dt(p.first)+" · Последнее "+dt(p.last):"Нет сообщений")+
        " · Сообщений "+p.messages+" · Эфиров в чате "+p.streams+" · Часто звучали по заказу зрителя ";
      const tracks=document.createElement("span");tracks.innerHTML=top(p.tracks);out.append(tracks);
      const details=document.createElement("div");
      details.textContent=p.rarity+" · Заказов "+p.orders+" · Серия эфиров "+p.streak+" · Исполнитель "+(p.artist||"—")+" · "+p.badges.join(" · ");
      const show=document.createElement("button");show.className="sm";show.textContent="Показать в OBS";
      show.onclick=()=>showPassport(p.login);out.append(details,show);
      const channel=ST?.ready?.streamer?.login?.toLowerCase();
      if(channel){
        const exportCard=document.createElement("button");
        exportCard.className="sm";exportCard.type="button";exportCard.textContent="Паспорт для зрителя · JSON";
        exportCard.onclick=()=>{
          const {login,messages,streams,orders,streak}=p;
          const file=new Blob([JSON.stringify({login,channel,messages,streams,orders,streak})],{type:"application/json"});
          const a=document.createElement("a");
          a.href=URL.createObjectURL(file);a.download="passport-"+login+".json";a.click();
          setTimeout(()=>URL.revokeObjectURL(a.href),3000);
          toast("Передайте файл лично зрителю. Он сможет добавить его на странице /passport после входа через Twitch.");
        };
        out.append(exportCard);
      }
    }catch{if(id===seq)out.textContent="Не удалось получить карточку"}
  };
  for(const [login] of i.logins){
    const b=document.createElement("button");b.textContent="@"+login;b.className="sm";
    b.onclick=()=>{input.value=login;form.requestSubmit()};
    form.nextElementSibling.append(b);
  }
}
function saveStreamCard(s,points,peaks){
  const c=document.createElement("canvas");c.width=1200;c.height=630;
  const g=c.getContext("2d");
  g.fillStyle="#101427";g.fillRect(0,0,c.width,c.height);
  function label(text,y,size,color="#f7f8ff"){
    g.fillStyle=color;g.font="bold "+size+"px sans-serif";g.fillText(text,60,y,1080);
  }
  label("Beg1nnnerOS    /    "+dt(s.started),78,28,"#94dccc");
  label(s.title||"Эфир",164,52);
  label("Зрители на пике   "+s.peak+"     •     Участники чата   "+s.chatters+"     •     Сообщения   "+s.messages,248,32);
  label("Чат по минутам    /    максимум "+(peaks[0]?.[1]||0),350,26,"#b7b9ff");
  g.fillStyle="#9995ff";
  const step=1080/points.length;
  points.forEach(([,n],index)=>{
    const height=190*n/(peaks[0]?.[1]||1);
    g.fillRect(60+index*step,570-height,Math.max(1,step*.86),height);
  });
  const a=document.createElement("a");a.href=c.toDataURL();a.download="stream-"+s.started+".png";a.click();
}
