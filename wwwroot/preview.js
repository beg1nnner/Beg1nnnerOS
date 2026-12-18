// ---------- колесо фортуны ----------
const WHEEL_BASES = {studio: "Студия", classic: "Классика", neon: "Неон", minimal: "Минимал", retro: "Терминал"};
const WL_COLORS = ["#8b5cf6", "#ec4899", "#f59e0b", "#10b981", "#3b82f6", "#ef4444", "#14b8a6", "#f97316", "#a855f7", "#22c55e", "#eab308", "#06b6d4"];
const WL_ACTIONS = {none: "Ничего", chat: "Сообщение в чат", alert: "МедиаАлерт", timeout: "Таймаут зрителю"};
let WL = null, WL_ID = "", WL_T = null;
const wlList = () => (S.wheel && S.wheel.wheels) || [];
const wlCur = () => wlList().find(w => w.id === WL_ID) || wlList()[0];
async function wlOpen() {
  $("wl-url").textContent = base() + "/wheel";
  $("wl-del").innerHTML = ICON.trash;
  if (!WL_ID) WL_ID = (S.wheel && S.wheel.active) || (wlList()[0] || {}).id || "";
  wlRender(); wlFrame();
  await wlLoad();
  clearInterval(WL_T);
  WL_T = setInterval(() => { if (!document.querySelector('[data-tab="wheel"]') || document.querySelector('[data-tab="wheel"]').classList.contains("hidden") || $("p-pro").classList.contains("hidden")) { clearInterval(WL_T); WL_T = null; return; } wlLoad(); }, 1200);
}
async function wlLoad() {
  try { WL = await api("/wheel", undefined, undefined, {quiet: true}); } catch (e) { return; }
  if (vwIs()) vwLoad();
  const cur = WL.current;
  $("wl-state").textContent = cur ? (WL.current_result ? `${tr("Выпало")}: ${WL.current_result}` : tr("крутится…")) : tr("ожидает");
  if (cur) CreatorName.mark($("wl-state"),WL.current_result);
  $("wl-state").className = "pill " + (cur ? "ok" : "");
  $("wl-skip").disabled = !cur; $("wl-clear").disabled = !WL.queue.length;
  $("wl-queue").innerHTML = WL.queue.length ? `<div class="micro">${tr("Очередь")} · ${WL.queue.length}</div>` + WL.queue.map((q, i) =>
    `<div class="wl-q"><span class="num muted">${i + 1}</span><span class="grow"><b data-noi18n>${esc(q.wheel)}</b> · <span data-noi18n>${CreatorName.html(q.user || tr(WL_SRC[q.source] || q.source),q.login)}</span>${q.test ? ` <span class="pill">${tr("проверка")}</span>` : ""}</span>
      <button class="ib" aria-label="${esc(tr("Убрать из очереди"))}" title="${esc(tr("Убрать из очереди"))}" onclick="api('/wheel/remove',{id:${q.id}}).then(wlLoad)">${ICON.x || "×"}</button></div>`).join("") : "";
  const h = WL.history || [];
  $("wl-hist").innerHTML = h.map(x => `<div class="lg"><span class="k">${new Date(x.ts * 1000).toLocaleTimeString()}</span>
    <span class="lg-t"><b data-noi18n>${CreatorName.html(x.result)}</b> — <span data-noi18n>${esc(x.wheel)}</span>, ${CreatorName.html(x.user || tr(WL_SRC[x.source] || x.source),x.login)}${x.test ? " · " + tr("проверка") : ""}${x.action ? " · " + esc(x.action) : ""}</span></div>`).join("")
    || emptyBox("Колесо ещё не крутили", "Здесь появятся результаты — кто крутил и что выпало.");
  if (!$("wl-sectors").contains(document.activeElement)) wlRenderSectors();   // список алертов мог измениться
}
const WL_SRC = {panel: "панель", dock: "док-панель", hotkey: "горячая клавиша", reward: "награда", donation: "донат", chat: "команда в чате", giveaway: "розыгрыш"};
function wlRender() {
  const list = wlList(), w = wlCur();
  if (w) WL_ID = w.id;
  $("wl-sel").innerHTML = list.map(x => `<option value="${esc(x.id)}" data-noi18n>${esc(x.name)}</option>`).join("");
  $("wl-sel").value = WL_ID;
  const th = $("wl-theme"), custom = ((S.pro && S.pro.themes) || []).filter(t => t.kind === "wheel");
  th.innerHTML = Object.entries(WHEEL_BASES).map(([k, v]) => `<option value="${k}">${tr(v)}</option>`).join("")
    + custom.map(t => `<option value="custom:${esc(t.id)}" data-noi18n>${esc(t.name)}</option>`).join("");
  th.value = getPath(S, "wheel.theme") || "studio";
  $("wl-del").disabled = list.length < 2;
  if (!w) return;
  $("wl-name").value = w.name || "";
  const isV = w.type === "viewers", tab = document.querySelector('[data-tab="wheel"]');
  tab.classList.toggle("is-v", isV);
  ["wl-normal", "wl-ctl"].forEach(id => $(id).classList.toggle("hidden", isV));
  ["vw-cfg", "vw-ctl", "vw-live"].forEach(id => $(id).classList.toggle("hidden", !isV));
  $("wl-sec-v").textContent = (getPath(S, "wheel.spin_sec") || 6) + " " + tr("сек");
  $("wl-vol-v").textContent = getPath(S, "wheel.volume") ?? 60;
  if (isV) { vwRenderCfg(); if (!VWS || VWS.id !== w.id) { VWS = null; VW_OPEN.clear(); } vwLoad(); return; }
  const rw = w.reward || {};
  $("wl-rw-on").checked = !!rw.enabled; $("wl-rw-title").value = rw.title || ""; $("wl-rw-cost").value = rw.cost || 500;
  $("wl-rw-f").classList.toggle("hidden", !rw.enabled);
  $("wl-sec-v").textContent = (getPath(S, "wheel.spin_sec") || 6) + " " + tr("сек");
  $("wl-vol-v").textContent = getPath(S, "wheel.volume") ?? 60;
  wlRenderSectors();
}
function wlRenderSectors() {
  const w = wlCur(); if (!w) return;
  const secs = w.sectors || [], total = secs.reduce((a, x) => a + Math.max(1, +x.weight || 1), 0);
  const alerts = (WL && WL.alerts) || [];
  $("wl-sectors").innerHTML = secs.map((x, i) => {
    const act = x.action || "none", lbl = esc(x.name || tr("сектор") + " " + (i + 1));
    const param = act === "chat" ? `<input value="${esc(x.text || "")}" maxlength="300" placeholder="${esc(tr("{user}, тебе повезло!"))}" aria-label="${esc(tr("Текст сообщения"))} · ${lbl}" oninput="wlSec(${i},'text',this.value)">`
      : act === "alert" ? `<select class="wl-al" aria-label="${esc(tr("Какой алерт"))} · ${lbl}" onchange="wlSec(${i},'alert_id',this.value)"><option value="">${tr("выберите алерт")}</option>${alerts.map(a => `<option value="${esc(a.id)}"${a.id === x.alert_id ? " selected" : ""}>${esc(a.name)}</option>`).join("")}</select>`
      : act === "timeout" ? `<input type="number" min="1" max="1209600" value="${+x.seconds || 60}" aria-label="${esc(tr("Таймаут, секунд"))} · ${lbl}" oninput="wlSec(${i},'seconds',+this.value)"><span class="small muted">${tr("сек")}</span>` : "";
    return `<tr><td><input type="color" class="no-hex" value="${esc(x.color || WL_COLORS[i % WL_COLORS.length])}" aria-label="${esc(tr("Цвет сектора"))} · ${lbl}" oninput="wlSec(${i},'color',this.value)"></td>
      <td><input class="wl-nm" value="${esc(x.name || "")}" maxlength="30" aria-label="${esc(tr("Название сектора"))} ${i + 1}" oninput="wlSec(${i},'name',this.value)"></td>
      <td><input class="wl-w" type="number" min="1" max="1000" value="${+x.weight || 1}" aria-label="${esc(tr("Вес"))} · ${lbl}" oninput="wlSec(${i},'weight',Math.max(1,+this.value||1),true)"></td>
      <td class="num muted" data-chance="${i}">${Math.round(Math.max(1, +x.weight || 1) / total * 1000) / 10}%</td>
      <td><div class="wl-act"><select aria-label="${esc(tr("Действие"))} · ${lbl}" onchange="wlSec(${i},'action',this.value,true)">${Object.entries(WL_ACTIONS).map(([k, v]) => `<option value="${k}"${k === act ? " selected" : ""}>${tr(v)}</option>`).join("")}</select>${param}</div></td>
      <td><button class="ib danger" aria-label="${esc(tr("Удалить сектор"))} · ${lbl}" title="${esc(tr("Удалить сектор"))}" onclick="wlSecDel(${i})" ${secs.length <= 2 ? "disabled" : ""}>${ICON.trash}</button></td></tr>`;
  }).join("");
  $("wl-count").textContent = `${secs.length} ${tr("из")} 24 · ${tr("минимум 2")}`;
  $("wl-addsec").disabled = secs.length >= 24;
}
function wlChanged(rerender) {
  if (rerender) wlRenderSectors();
  else {   // только пересчитать шансы — не трогаем поля, в которых человек печатает
    const secs = wlCur().sectors, total = secs.reduce((a, x) => a + Math.max(1, +x.weight || 1), 0);
    secs.forEach((x, i) => { const td = document.querySelector(`[data-chance="${i}"]`); if (td) td.textContent = Math.round(Math.max(1, +x.weight || 1) / total * 1000) / 10 + "%"; });
  }
  wlPreview();
  queueSave(null, 600);
}
function wlSec(i, k, v, rerender) { wlCur().sectors[i][k] = v; wlChanged(rerender || k === "weight"); }
function wlSet(k, v) { wlCur()[k] = v; if (k === "name") { const o = $("wl-sel").selectedOptions[0]; if (o) o.textContent = v; } wlPreview(); queueSave(null, 600); }
function wlReward(k, v) { const w = wlCur(); w.reward = w.reward || {}; w.reward[k] = v; $("wl-rw-f").classList.toggle("hidden", !w.reward.enabled);
  if (k === "enabled" && v && !w.reward.title) { w.reward.title = tr("Крутить колесо") + " «" + w.name + "»"; $("wl-rw-title").value = w.reward.title.slice(0, 45); }
  queueSave(null, 800); }
function wlSecAdd() {
  const w = wlCur(); if (w.sectors.length >= 24) return;
  w.sectors.push({name: tr("Сектор") + " " + (w.sectors.length + 1), weight: 1, color: WL_COLORS[w.sectors.length % WL_COLORS.length], action: "none"});
  wlChanged(true);
  const inputs = document.querySelectorAll("#wl-sectors .wl-nm"); const last = inputs[inputs.length - 1]; if (last) { last.focus(); last.select(); }
}
function wlSecDel(i) { const w = wlCur(); if (w.sectors.length <= 2) return; w.sectors.splice(i, 1); wlChanged(true); }
function wlPick(id) { WL_ID = id; S.wheel.active = id; queueSave(null, 300); wlRender(); wlPreview(); }
function wlNewId() { return Math.random().toString(36).slice(2, 10); }
function wlAdd() {
  const w = {id: wlNewId(), name: tr("Новое колесо"), reward: {enabled: false, title: "", cost: 500},
    sectors: [1, 2, 3, 4].map(n => ({name: tr("Сектор") + " " + n, weight: 1, color: WL_COLORS[n - 1], action: "none"}))};
  S.wheel.wheels.push(w); wlPick(w.id); $("wl-name").focus(); $("wl-name").select();
}
function wlDup() {
  const c = JSON.parse(JSON.stringify(wlCur())); c.id = wlNewId(); c.name = (c.name + " " + tr("копия")).slice(0, 40);
  if (c.reward) c.reward.enabled = false;
  if (c.viewer) (c.viewer.rewards || []).forEach(r => r.title = (r.title + " 2").slice(0, 45));
  S.wheel.wheels.push(c); wlPick(c.id);
}
async function wlDel() {
  const w = wlCur(); if (wlList().length < 2) return;
  if (w.type === "viewers" && VWS && VWS.sectors.length)
    if (!await confirmDlg({title: "На колесе есть секторы", text: "Сначала очистите колесо — так баллы за ещё не подтверждённые покупки вернутся зрителям.", okLabel: "Всё равно удалить", danger: 1})) return;
  if (!await confirmDlg({title: "Удалить колесо?", text: `Колесо «${w.name}» и его награда за баллы будут удалены. Это нельзя отменить.`, okLabel: "Удалить", danger: 1})) return;
  S.wheel.wheels = wlList().filter(x => x.id !== w.id);
  wlPick(S.wheel.wheels[0].id);
}
function wlFrame() {
  const th = $("wl-theme").value || "studio";
  $("wl-frame").onload = () => setTimeout(wlPreview, 200);
  $("wl-frame").src = "/wheel?preview=1&theme=" + encodeURIComponent(th);
}
function wlPreview() {
  const w = wlCur(); if (!w) return;
  if (w.type === "viewers") { vwPreview(); return; }
  try { $("wl-frame").contentWindow.postMessage({type: "b1-wheel", wheel: {name: w.name, sectors: (w.sectors || []).filter(x => (x.name || "").trim())}}, "*"); } catch (e) {}
}
async function wlSpin(test) {
  await flushSave();
  try { await api("/wheel/spin", {wheel: WL_ID, test}); toast(test ? "Проверка: колесо крутится в OBS" : "Колесо запущено"); } catch (e) {}
  wlLoad();
}

// ---------- очередь: удаление с возвратом баллов, кэш, проверка скорости ----------
async function qRemove(id) {
  const t = (window.MUS_Q || []).find(x => x.id === id);
  if (t && t.pay === "pending" && !await confirmDlg({title: `Удалить «${t.title}» из очереди?`, text: "Баллы вернутся зрителю.", okLabel: "Удалить и вернуть баллы", danger: 1})) return;
  await api("/music/remove", {id});
}
async function qClear() {
  const n = (window.MUS_Q || []).filter(x => x.pay === "pending").length;
  if (!await confirmDlg({title: "Очистить очередь?", text: tr("Все треки из очереди будут удалены.") + (n ? " " + tr("Баллы за неподтверждённые заказы вернутся зрителям") + `: ${n}.` : ""), okLabel: "Очистить очередь", danger: 1})) return;
  const r = await api("/music/clear", {});
  if (r && r.pending) toast(tr("Очередь очищена, возвраты ожидают подтверждения") + ": " + r.pending);
}
const mb = b => (b / 1048576 >= 1024 ? (b / 1073741824).toFixed(1).replace(".", ",") + " " + tr("ГБ") : Math.round(b / 1048576) + " " + tr("МБ"));
async function cacheLoad() {
  try { const r = await api("/music/cache", {}, undefined, {quiet: true}); $("m-cache").textContent = `${tr("Кэш музыки")}: ${tr("занято")} ${mb(r.used)}` + (r.limit ? ` ${tr("из")} ${mb(r.limit)}` : ` · ${tr("файлы старше суток удаляются")}`); } catch (e) {}
}
async function cacheClear() {
  if (!await confirmDlg({title: "Очистить кэш музыки?", text: "Скачанные треки удалятся с диска. Играющий трек и очередь не затронуты; при следующем заказе трек скачается заново.", okLabel: "Очистить", danger: 1})) return;
  const r = await api("/music/cache_clear", {});
  toast(tr("Освобождено") + " " + mb(r.freed)); cacheLoad();
}
const BENCH_DEFAULT = ["Imagine Dragons — Believer", "Кино — Группа крови", "Daft Punk — Get Lucky", "Ария — Беспечный ангел", "The Weeknd — Blinding Lights",
  "https://www.youtube.com/watch?v=dQw4w9WgXcQ", "https://www.youtube.com/watch?v=kJQP7kiw5Fk", "https://www.youtube.com/watch?v=JGwWNGJdvx8",
  "https://www.youtube.com/watch?v=9bZkp7q19f0", "https://www.youtube.com/watch?v=hTWKbfoikeg"];
function benchOpen() {
  dlgOpen((box) => {
    const ok = dlgHead(box, {title: "Проверка скорости заказа", text: "Каждый заказ проходит двумя способами — прежним и новым — и замеряется по шагам. Очередь, кэш и баллы не затрагиваются; займёт несколько минут.", okLabel: "Запустить"});
    const body = box.querySelector(".dlg-body");
    body.innerHTML = `<label class="f"><span>${esc(tr("Заказы: по одному в строке (названия и ссылки YouTube)"))}</span><textarea id="bench-items" class="u-minh-160px">${esc(BENCH_DEFAULT.join("\n"))}</textarea></label>`;
    return {ok, accept: () => body.querySelector("#bench-items").value.split("\n").map(x => x.trim()).filter(Boolean), cancel: () => null, focus: body.querySelector("textarea")};
  }).then(async items => {
    if (!items) return;
    await api("/music/bench", {items}); toast("Проверка запущена — результат появится в «Музыка → Заказы»");
  });
}
function benchRender(b) {
  let box = $("bench-box");
  if (!box) { box = document.createElement("div"); box.id = "bench-box"; box.className = "card"; document.querySelector('#p-music [data-tab="orders"]').prepend(box); }
  const f = x => x < 0 ? "—" : x.toFixed(1).replace(".", ",");
  const rows = (b.rows || []).map(r => `<div class="bench-row"><div class="small u-wb-all" data-noi18n>${esc(r.query.replace(/^https?:\/\/(www\.)?/, ""))}</div>
    <div class="bench-n"><span class="muted">${tr("было")}</span> ${r.old.error ? `<span class="u-c-warn">${esc(r.old.error)}</span>` : `${f(r.old.search)} · ${f(r.old.info)} · ${f(r.old.download)} · ${f(r.old.loudness)} = <b>${f(r.old.total)}</b>`}</div>
    <div class="bench-n"><span class="muted">${tr("стало")}</span> ${r.new.error ? `<span class="u-c-warn">${esc(r.new.error)}</span>` : `${f(r.new.search)} · ${f(r.new.info)} · ${f(r.new.download)} · (${f(r.new.loudness)}) = <b>${f(r.new.total)}</b>`}</div></div>`).join("");
  const html = `<div class="row"><h3 class="grow u-m-0">${tr("Проверка скорости заказа")}</h3><span class="small muted">${b.running ? `${tr("идёт")}: ${b.done} ${tr("из")} ${b.total}` : b.error ? esc(b.error) : `${tr("запуск yt-dlp")}: ${f(b.launch)} ${tr("с")}`}</span>
    ${b.text ? `<button class="sm" onclick="navigator.clipboard.writeText(window.MUS_BENCH.text).then(()=>toast('Таблица скопирована'))">${tr("Копировать таблицу")}</button>` : ""}</div>
    <div class="small muted u-mt-1">${tr("Секунды: поиск · сведения · загрузка · громкость = всего. В новом способе громкость меряется во время воспроизведения и в «всего» не входит.")}</div>
    <div class="u-mt-2">${rows}</div>`;
  setHTML(box, html);
}

// ---------- колесо зрителей ----------
// Секторы появляются из покупок награды за баллы; вес сектора — сумма баллов. Настройки — в самом колесе (wheel.wheels[i].viewer),
// живое состояние сбора — /api/vwheel (секторы, вклады, проверка, история).
let VWS = null, VW_OPEN = new Set(), VW_BUSY = false;
const vwIs = () => (wlCur() || {}).type === "viewers";
const vwOpt = () => { const w = wlCur(); w.viewer = w.viewer || {}; return w.viewer; };
const VW_DEF = () => ({mode: "options", rewards: [{title: tr("Предложить вариант"), cost: 500, prompt: "", per_user: 0, total: 0, cooldown: 0, color: "#8B5CF6"}],
  approval: false, chat_add: true, add_template: "", chat_result: true, result_template: tr("Победил «{option}» — {chance}%, вложено {points}"),
  timer_min: 0, extend_sec: 0, extend_max: 120, show: "collect", spin_mode: "normal", auto_next: false, next_sec: 5, after_spin: "keep",
  spin_sec: 10, confirm_on_spin: false, after_finish: "hide", follower_days: 0, use_blocklist: true});
const VW_TPL = {participants: "{user} на колесе — шанс {chance}%", options: "{user} добавил «{option}» — теперь {chance}%"};
function vwAdd() {
  const w = {id: wlNewId(), name: tr("Колесо зрителей"), type: "viewers", reward: {enabled: false, title: "", cost: 500}, sectors: [], viewer: VW_DEF()};
  w.viewer.add_template = tr(VW_TPL.options);
  const used = new Set(wlList().flatMap(x => ((x.viewer || {}).rewards || []).map(r => r.title)));
  let n = 1; while (used.has(w.viewer.rewards[0].title)) w.viewer.rewards[0].title = tr("Предложить вариант") + " " + (++n);
  S.wheel.wheels.push(w); wlPick(w.id); $("wl-name").focus(); $("wl-name").select();
}
function vwSet(k, v) {
  const o = vwOpt();
  if (k === "mode") {
    if (VWS && (VWS.sectors.length || VWS.pending.length) && v !== (o.mode || "participants")) {
      toast("Режим нельзя сменить, пока на колесе есть секторы — сначала очистите колесо", true); $("vw-mode").value = o.mode || "participants"; segSync(); return;
    }
    // шаблон сообщения о покупке — под режим, если его не меняли вручную
    const was = o.mode || "participants";
    if (!o.add_template || o.add_template === tr(VW_TPL[was])) o.add_template = tr(VW_TPL[v]);
    (o.rewards || []).forEach(r => { if (r.title === tr("Предложить вариант") && v === "participants") r.title = tr("Участие в колесе"); if (r.title === tr("Участие в колесе") && v === "options") r.title = tr("Предложить вариант"); });
  }
  setPath(o, k, v); vwRenderCfg(); vwPreview(); queueSave($("vw-cfg"), 700);
}
function vwRenderCfg() {
  const w = wlCur(), o = vwOpt(), mode = o.mode || "participants", tab = document.querySelector('[data-tab="wheel"]');
  tab.classList.toggle("is-elim", o.spin_mode === "elimination");
  tab.classList.toggle("is-part", mode === "participants");
  $("vw-mode").value = mode;
  $("vw-mode-hint").textContent = tr(mode === "participants"
    ? "Зритель покупает награду — на колесе появляется сектор с его ником. Повторная покупка увеличивает его сектор."
    : "Зритель покупает награду и пишет вариант (игра, фильм, задание). Одинаковые варианты от разных зрителей складываются в один сектор.");
  const rs = o.rewards || [];
  $("vw-rewards").innerHTML = rs.map((r, i) => `<div class="vw-rw">
    <div class="vw-rw-top">
      <label class="f"><span>${tr("Цвет")}</span><input type="color" class="no-hex" value="${esc(r.color || "#8B5CF6")}" aria-label="${esc(tr("Цвет награды"))} ${i + 1}" oninput="vwRw(${i},'color',this.value.toUpperCase())"></label>
      <label class="f"><span>${tr("Название награды в Twitch")}</span><input maxlength="45" value="${esc(r.title || "")}" oninput="vwRw(${i},'title',this.value)"></label>
      <label class="f vw-cost"><span>${tr("Цена, баллов")}</span><input type="number" min="1" max="10000000" value="${+r.cost || 500}" oninput="vwRw(${i},'cost',+this.value)"></label>
      <button class="ib danger" aria-label="${esc(tr("Удалить награду"))} ${i + 1}" title="${esc(tr("Удалить награду"))}" onclick="vwRewardDel(${i})" ${rs.length <= 1 ? "disabled" : ""}>${ICON.trash}</button>
    </div>
    <label class="f u-mt-2"><span>${tr("Описание награды")}</span><input maxlength="200" value="${esc(r.prompt || "")}" placeholder="${esc(tr(mode === "participants" ? "Участие в колесе: чем больше баллов, тем больше ваш сектор" : "Напишите вариант: игра, фильм или задание (2–40 символов)"))}" oninput="vwRw(${i},'prompt',this.value)"></label>
    <div class="vw-rw-lim u-mt-2">
      <label class="f"><span>${tr("На зрителя за сбор")}</span><input type="number" min="0" max="1000" value="${+r.per_user || 0}" oninput="vwRw(${i},'per_user',+this.value)"></label>
      <label class="f"><span>${tr("Всего за сбор")}</span><input type="number" min="0" max="100000" value="${+r.total || 0}" oninput="vwRw(${i},'total',+this.value)"></label>
      <label class="f"><span>${tr("Кулдаун, сек")}</span><input type="number" min="0" max="604800" value="${+r.cooldown || 0}" oninput="vwRw(${i},'cooldown',+this.value)"></label>
    </div></div>`).join("") + (rs.length ? `<div class="small muted">${tr("Лимиты: 0 — без ограничения. Сверх лимита покупка отклоняется, баллы возвращаются.")}</div>` : "");
  $("vw-rw-count").textContent = `${rs.length} ${tr("из")} 3`;
  $("vw-rw-add").disabled = rs.length >= 3;
  document.querySelectorAll("[data-vw]").forEach(el => {
    const v = getPath(o, el.dataset.vw), d = getPath(VW_DEF(), el.dataset.vw);
    const val = v ?? d;
    if (el.type === "checkbox") el.checked = !!val; else if (document.activeElement !== el) el.value = val ?? "";
  });
  $("vw-sec-v").textContent = (o.spin_sec || 10) + " " + tr("сек");
  segSync();
}
document.addEventListener("input", e => {
  const el = e.target.closest && e.target.closest("[data-vw]"); if (!el || !vwIs()) return;
  const v = el.type === "checkbox" ? el.checked : el.hasAttribute("data-num") ? (el.value === "" ? 0 : +el.value) : el.value;
  setPath(vwOpt(), el.dataset.vw, v);
  if (el.dataset.vw === "spin_sec") $("vw-sec-v").textContent = v + " " + tr("сек");
  if (el.dataset.vw === "spin_mode") { document.querySelector('[data-tab="wheel"]').classList.toggle("is-elim", v === "elimination"); }
  queueSave(el, 700);
});
document.addEventListener("change", e => { const el = e.target.closest && e.target.closest("[data-vw]"); if (el && el.tagName === "SELECT" && vwIs()) el.dispatchEvent(new Event("input", {bubbles: true})); });
function vwRw(i, k, v) { vwOpt().rewards[i][k] = v; queueSave($("vw-rewards"), 900); if (k === "title" || k === "cost") vwPreview(); }
function vwRewardAdd() {
  const o = vwOpt(); o.rewards = o.rewards || []; if (o.rewards.length >= 3) return;
  const base = (o.rewards[0] || {}).title || tr("Награда"), costs = [500, 2000, 10000];
  o.rewards.push({title: (base + " ×" + (o.rewards.length + 1)).slice(0, 45), cost: costs[o.rewards.length] || 500, prompt: "", per_user: 0, total: 0, cooldown: 0,
    color: ["#8B5CF6", "#EC4899", "#F59E0B"][o.rewards.length] || "#8B5CF6"});
  vwRenderCfg(); queueSave($("vw-rewards"), 500);
}
function vwRewardDel(i) { const o = vwOpt(); if ((o.rewards || []).length <= 1) return; o.rewards.splice(i, 1); vwRenderCfg(); queueSave($("vw-rewards"), 500); }

async function vwLoad() {
  const w = wlCur(); if (!w || w.type !== "viewers") return;
  let st;
  try { st = await api("/vwheel?wheel=" + encodeURIComponent(w.id), undefined, undefined, {quiet: true}); } catch (e) { return; }
  if (!vwIs() || wlCur().id !== w.id) return;
  VWS = st; vwRenderLive(); vwPreview();
}
const VW_STATUS = {idle: "Сбор не начат", open: "Сбор открыт", closed: "Сбор закрыт", spinning: "Крутится…", between: "Между вращениями", done: "Победитель выбран"};
function vwFmt(n) { return Number(n || 0).toLocaleString(window.I18N_LANG === "en" ? "en-US" : "ru-RU"); }
function vwTime(sec) { return Math.floor(sec / 60) + ":" + String(sec % 60).padStart(2, "0"); }
function vwRenderLive() {
  const st = VWS; if (!st) return;
  const o = vwOpt(), elim = o.spin_mode === "elimination", part = st.participants;
  $("vw-st").textContent = tr(VW_STATUS[st.status] || st.status);
  $("vw-st").className = "pill " + (st.status === "open" ? "ok" : st.status === "spinning" ? "warn" : "");
  $("vw-timer").textContent = st.status === "open" && st.ends_in ? vwTime(st.ends_in) : st.status === "between" && st.next_in ? tr("дальше через") + " " + st.next_in + " " + tr("сек") : "";
  $("vw-total").textContent = st.sectors.length ? `${st.sectors.length} ${tr(ruPlural(st.sectors.length, ["сектор", "сектора", "секторов"]))} · ${vwFmt(st.total)} ${tr("баллов")}` : "";
  const spinning = st.status === "spinning";
  $("vw-open").classList.toggle("hidden", st.status === "open");
  $("vw-close").classList.toggle("hidden", st.status !== "open");
  $("vw-open").disabled = spinning;
  $("vw-open").textContent = tr(st.status === "done" ? "Новый сбор" : st.status === "closed" && st.sectors.length ? "Продолжить сбор" : "Открыть сбор");
  $("vw-spin").classList.toggle("hidden", st.status === "between");
  $("vw-next").classList.toggle("hidden", st.status !== "between");
  $("vw-spin").disabled = spinning || st.sectors.length < 2;
  $("vw-spin").textContent = tr(st.status === "done" ? "Крутить ещё раз" : elim ? "Крутить на выбывание" : "Крутить");
  $("vw-reroll").classList.toggle("hidden", !(st.status === "done" && part && st.winner));
  $("vw-hint").textContent = tr(st.status === "idle" ? "Откройте сбор — награды станут доступны зрителям. Закройте сбор, когда пора крутить; вращение само закрывает сбор."
    : st.status === "open" ? "Покупки поступают прямо сейчас. «Крутить» закроет сбор и запустит колесо."
    : st.sectors.length < 2 && st.status !== "done" ? "Чтобы крутить, нужно хотя бы 2 сектора." : "");
  const win = st.winner;
  $("vw-winner").classList.toggle("hidden", !win);
  if (win) {
    const seen = win.seen_ago >= 0 ? " · " + (win.seen_ago < 90 ? tr("был в чате только что") : tr("был в чате") + " " + Math.round(win.seen_ago / 60) + " " + tr("мин назад")) : "";
    $("vw-winner").innerHTML = `<div class="micro">${tr("Победитель")}</div><b data-noi18n>${CreatorName.html(win.name,win.login)}</b> <span class="small muted">· ${vwFmt(win.points)} ${tr("баллов")}${esc(seen)}</span>`;
  }
  // проверка вариантов
  const pend = st.pending || [];
  $("vw-pending").classList.toggle("hidden", !pend.length);
  $("vw-pending").innerHTML = pend.length ? `<div class="micro">${tr("На проверке")} · ${pend.length}</div>` + pend.map(p => `<div class="vw-pend">
      <span class="grow"><b data-noi18n>${esc(p.text)}</b> <span class="small muted">· <span data-noi18n>${CreatorName.html(p.user,p.login)}</span> · ${vwFmt(p.points)}</span></span>
      <button class="sm primary" onclick="vwApprove('${esc(p.id)}',true)">${tr("Одобрить")}</button>
      <button class="sm danger" onclick="vwApprove('${esc(p.id)}',false)">${tr("Отклонить и вернуть баллы")}</button></div>`).join("") : "";
  // таблица секторов: по сумме, клик — вклады
  const n = st.sectors.length, order = st.sectors.map((x, i) => ({x, i})).sort((a, b) => b.x.points - a.x.points);
  const PAL = ["#8b5cf6", "#ec4899", "#f59e0b", "#10b981", "#3b82f6", "#ef4444", "#14b8a6", "#f97316", "#a855f7", "#22c55e", "#eab308", "#06b6d4"];
  $("vw-sectors").innerHTML = order.map(({x, i}) => {
    const open = VW_OPEN.has(x.id), dis = spinning ? "disabled" : "";
    const sim = x.similar ? `<span class="vw-sim"><span>${tr("Похоже на")} <span data-noi18n>«${esc(x.similar_name)}»</span></span><button class="sm" onclick="event.stopPropagation();vwMerge('${x.id}','${x.similar}')" ${dis}>${tr("Объединить")}</button></span>` : "";
    return `<tr class="vw-row" onclick="vwToggle('${x.id}')" aria-expanded="${open}"><td><div class="vw-name"><span class="vw-dot" style="background:${PAL[i % PAL.length]}"></span><b data-noi18n>${CreatorName.html(x.name,x.login)}</b>${sim}</div></td>
      <td class="num">${vwFmt(x.points)}</td><td class="num">${esc(x.chance)}%</td><td class="num">${x.contributors}</td>
      <td><div class="vw-acts" onclick="event.stopPropagation()">
        <button class="ib" aria-label="${esc(tr("Переименовать"))} · ${esc(x.name)}" title="${esc(tr("Переименовать"))}" onclick="vwRename('${x.id}')" ${dis}>${ICON.edit}</button>
        <button class="ib" aria-label="${esc(tr("Изменить сумму"))} · ${esc(x.name)}" title="${esc(tr("Изменить сумму"))}" onclick="vwPoints('${x.id}')" ${dis}>${ICON.coin}</button>
        <button class="ib" aria-label="${esc(tr("Объединить с другим"))} · ${esc(x.name)}" title="${esc(tr("Объединить с другим"))}" onclick="vwMergePick('${x.id}')" ${dis || n < 2 ? "disabled" : ""}>${ICON.list}</button>
        <button class="ib danger" aria-label="${esc(tr("Удалить сектор"))} · ${esc(x.name)}" title="${esc(tr("Удалить сектор"))}" onclick="vwDelete('${x.id}')" ${dis}>${ICON.trash}</button></div></td></tr>`
      + (open ? `<tr class="vw-contribs"><td colspan="5"><div class="log">${(x.contribs || []).map(c => `<div class="lg"><span class="k">${new Date(c.ts * 1000).toLocaleTimeString()}</span><span class="lg-t"><b data-noi18n>${CreatorName.html(c.user,c.login)}</b> +${vwFmt(c.points)}${c.source === "donation" ? " · " + tr("донат") : c.source === "manual" ? " · " + tr("вручную") : c.confirmed ? "" : " · " + tr("ещё не подтверждена")}</span></div>`).join("") || `<span class="muted small">${tr("Сумма задана вручную")}</span>`}</div></td></tr>` : "");
  }).join("") || `<tr><td colspan="5">${emptyBox(st.status === "open" ? "Ждём первые покупки" : "Секторов пока нет", part ? "Зритель покупает награду — на колесе появляется сектор с его ником." : "Зритель покупает награду и пишет вариант — он появляется на колесе.")}</td></tr>`;
  $("vw-clear").disabled = spinning || (!n && !pend.length && st.status === "idle");
  const outs = st.out_sectors || [];
  $("vw-out").textContent = outs.length ? `${tr(elim ? "Выбыли" : "Убраны с колеса")}: ` + outs.map(x => x.name + (x.no_answer ? " (" + tr("не ответил") + ")" : "")).join(", ") : "";
  if (outs.some(x=>CreatorName.is(x.name))) $("vw-out").innerHTML=CreatorName.systemText($("vw-out").textContent);
  // права и баллы канала
  const rw = st.rewards || {}, perm = $("vw-perm");
  let msg = "", btn = "";
  if (!rw.connected) { msg = "Войдите через Twitch — без входа программа не может создать награды за баллы."; btn = `<button class="sm primary" onclick="twLogin('streamer')">${tr("Войти через Twitch")}</button>`; }
  else if (rw.no_points) msg = "У канала нет баллов канала: они появляются у компаньонов и партнёров Twitch. Колесо зрителей работает только с баллами — секторы можно добавлять вручную.";
  else if (rw.scope_missing) { msg = "Программе не хватает права управлять наградами за баллы. Переподключите Twitch — права запросятся заново."; btn = `<button class="sm primary" onclick="twLogin('streamer')">${tr("Переподключить Twitch")}</button>`; }
  else if (rw.foreign) msg = "Награда с таким названием уже создана на Twitch другим способом входа — программа не сможет возвращать за неё баллы. Удалите её в панели Twitch или переименуйте награду здесь.";
  perm.classList.toggle("hidden", !msg);
  perm.innerHTML = msg ? `${esc(tr(msg))}${btn ? `<div class="row">${btn}</div>` : ""}` : "";
  // история
  $("vw-hist").innerHTML = (st.history || []).map(h => `<div class="lg"><span class="k">${new Date(h.ts * 1000).toLocaleString()}</span>
    <span class="lg-t"><b data-noi18n>${CreatorName.html(h.winner)}</b> — ${esc(h.chance)}%, ${vwFmt(h.points)} ${tr("баллов")} · ${h.sectors} ${tr(ruPlural(h.sectors, ["сектор", "сектора", "секторов"]))}, ${h.contributors} ${tr(ruPlural(h.contributors, ["вкладчик", "вкладчика", "вкладчиков"]))}${h.elimination ? " · " + tr("на выбывание") : ""}</span></div>`).join("")
    || emptyBox("Колесо ещё не разыгрывали", "Здесь появятся победители прошлых колёс.");
}
function vwToggle(id) { if (VW_OPEN.has(id)) VW_OPEN.delete(id); else VW_OPEN.add(id); vwRenderLive(); }
function vwPreview() {
  const w = wlCur(); if (!w || w.type !== "viewers") return;
  const o = vwOpt(), rs = (o.rewards || []).filter(r => (r.title || "").trim());
  const ov = (VWS && VWS.overlay) || {name: w.name, status: "idle", sectors: [], top: [], left: 0};
  const label = rs.length ? `${rs[0].title} — ${rs.map(r => vwFmt(r.cost || 500)).join(" / ")} ${tr("баллов")}` : "";
  const v = Object.assign({}, ov, {name: w.name, show: true, label: ov.status === "open" || ov.status === "idle" ? label : ""});
  try { $("wl-frame").contentWindow.postMessage({type: "b1-vwheel", viewer: v}, "*"); } catch (e) {}
}
async function vwCall(path, body) {
  if (VW_BUSY) return null; VW_BUSY = true;
  try { await flushSave(); const r = await api("/vwheel/" + path, Object.assign({wheel: WL_ID}, body || {})); if (r && r.sectors) { VWS = r; vwRenderLive(); vwPreview(); } return r; }
  catch (e) { return null; } finally { VW_BUSY = false; }
}
async function vwAct(what) {
  const r = await vwCall(what);
  if (r) toast(what === "open" ? "Сбор открыт — награды доступны зрителям" : what === "close" ? "Сбор закрыт — награды на паузе" : "Колесо крутится в OBS");
}
async function vwReroll() {
  if (!await confirmDlg({title: "Перевыбрать победителя?", text: "Текущий победитель уйдёт с колеса, и колесо крутится ещё раз среди остальных.", okLabel: "Перевыбрать"})) return;
  if (await vwCall("reroll")) toast("Колесо крутится ещё раз");
}
async function vwApprove(id, ok) { if (await vwCall("approve", {id, ok})) toast(ok ? "Вариант добавлен на колесо" : "Вариант отклонён, баллы возвращены"); }
const vwSec = id => ((VWS && VWS.sectors) || []).find(x => x.id === id);
async function vwRename(id) {
  const x = vwSec(id); if (!x) return;
  const v = await promptDlg({title: "Переименовать сектор", value: x.name, okLabel: "Сохранить"});
  if (v != null && v.trim() && v.trim() !== x.name) await vwCall("rename", {sector: id, name: v.trim()});
}
async function vwPoints(id) {
  const x = vwSec(id); if (!x) return;
  const v = await promptDlg({title: "Сумма баллов сектора", text: "Шанс пересчитается. Вклады зрителей останутся в истории сектора.", value: String(x.points), okLabel: "Сохранить"});
  const n = Math.round(+String(v || "").replace(/\s/g, ""));
  if (v != null && n >= 1) await vwCall("points", {sector: id, points: n});
  else if (v != null) toast("Сумма — целое число от 1", true);
}
async function vwMerge(id, into) { if (await vwCall("merge", {sector: id, into})) toast("Секторы объединены"); }
async function vwMergePick(id) {
  const x = vwSec(id); if (!x) return;
  const others = VWS.sectors.filter(y => y.id !== id).sort((a, b) => b.points - a.points);
  const into = await dlgOpen((box) => {
    const ok = dlgHead(box, {title: "Объединить секторы", text: `Баллы и вклады «${x.name}» перейдут в выбранный сектор.`, okLabel: "Объединить"});
    const sel = document.createElement("select"); sel.setAttribute("aria-label", tr("С каким сектором"));
    sel.innerHTML = others.map(y => `<option value="${esc(y.id)}">${esc(y.name)} · ${vwFmt(y.points)}</option>`).join("");
    box.querySelector(".dlg-body").appendChild(sel);
    return {ok, accept: () => sel.value, cancel: () => null, focus: sel};
  });
  if (into) await vwMerge(id, into);
}
async function vwDelete(id) {
  const x = vwSec(id); if (!x) return;
  const res = await dlgOpen((box) => {
    const ok = dlgHead(box, {title: `Удалить сектор «${x.name}»?`, okLabel: "Удалить", danger: 1});
    const body = box.querySelector(".dlg-body");
    if (x.refundable > 0) {
      body.innerHTML = `<label class="switch"><input type="checkbox" checked> ${esc(tr("Вернуть баллы зрителям"))} (${x.refundable})</label>`
        + (x.not_refundable ? `<p class="small muted u-mt-2">${esc(tr("За часть покупок вернуть баллы нельзя — они уже подтверждены на Twitch"))}: ${x.not_refundable}.</p>` : "");
    } else if (x.not_refundable) {
      body.innerHTML = `<p class="small">${esc(tr("Вернуть баллы не получится: покупки уже подтверждены на Twitch. Если нужно, верните их вручную в «Очереди запросов наград» на Twitch."))}</p>`;
    } else body.innerHTML = `<p class="small muted">${esc(tr("В этом секторе нет покупок за баллы."))}</p>`;
    const cb = body.querySelector("input[type=checkbox]");
    return {ok, accept: () => ({refund: cb ? cb.checked : false}), cancel: () => null, focus: box.querySelector("[data-cancel]")};
  });
  if (!res) return;
  const r = await vwCall("delete", {sector: id, refund: res.refund});
  if (r) toast(r.refunded ? `${tr("Сектор удалён, баллы возвращены")}: ${r.refunded}` : "Сектор удалён");
}
async function vwAddManual() {
  const res = await dlgOpen((box) => {
    const ok = dlgHead(box, {title: "Добавить сектор вручную", text: "Для донатов наличными, вариантов стримера и т. п. Сумма — в баллах.", okLabel: "Добавить"});
    const body = box.querySelector(".dlg-body");
    body.innerHTML = `<label class="f"><span>${esc(tr(vwOpt().mode === "options" ? "Вариант" : "Ник участника"))}</span><input maxlength="40" id="vw-m-name"></label>
      <label class="f u-mt-2"><span>${esc(tr("Сумма, баллов"))}</span><input type="number" min="1" value="500" id="vw-m-pts"></label>`;
    return {ok, accept: () => ({name: body.querySelector("#vw-m-name").value.trim(), points: +body.querySelector("#vw-m-pts").value}), cancel: () => null, focus: body.querySelector("#vw-m-name")};
  });
  if (!res) return;
  if (!res.name) { toast("Напишите название сектора", true); return; }
  if (!(res.points >= 1)) { toast("Сумма — от 1 балла", true); return; }
  if (await vwCall("add", res)) toast("Сектор добавлен");
}
async function vwClear() {
  const can = ((VWS && VWS.sectors) || []).reduce((a, x) => a + (x.refundable || 0), 0) + ((VWS && VWS.pending) || []).length;
  if (!await confirmDlg({title: "Очистить колесо?", text: "Все секторы и вклады будут убраны." + (can ? ` ${tr("За ещё не подтверждённые покупки баллы вернутся")}: ${can}.` : ""), okLabel: "Очистить", danger: 1})) return;
  const r = await vwCall("clear");
  if (r) toast(r.refunded ? `${tr("Колесо очищено, баллы возвращены")}: ${r.refunded}` : "Колесо очищено");
}

// ---------- поддержка разработчика ----------
// Адрес задан в одном месте — Config.SupportUrl в программе; панель получает его в /state. Никаких счётчиков и проверок.
let SUPPORT_URL = "";
function openSupport() { if (SUPPORT_URL) window.open(SUPPORT_URL, "_blank", "noopener"); }
const ruPlural = (n, f) => { const a = n % 10, b = n % 100; return f[a === 1 && b !== 11 ? 0 : a >= 2 && a <= 4 && (b < 12 || b > 14) ? 1 : 2]; };
// строка для итогов стрима: только ненулевые показатели; нет данных или стрим короче 10 минут — блока нет
function thanksLine(t) {
  if (!t || (t.duration || 0) < 600) return "";
  const en = window.I18N_LANG === "en";
  const parts = [[t.orders, ["заказ музыки", "заказа музыки", "заказов музыки"], ["music request", "music requests"]],
    [t.commands, ["команду", "команды", "команд"], ["command", "commands"]], [t.events, ["событие", "события", "событий"], ["event", "events"]]]
    .filter(p => p[0] > 0).map(([n, ru, enf]) => `${n} ${en ? enf[n === 1 ? 0 : 1] : ruPlural(n, ru)}`);
  if (!parts.length) return "";
  const list = parts.length > 1 ? parts.slice(0, -1).join(", ") + (en ? " and " : " и ") + parts[parts.length - 1] : parts[0];
  return en ? `During this stream Beg1nnnerOS handled ${list}. If the app helped, thank the developer.`
    : `За этот стрим Beg1nnnerOS обработала ${list}. Если программа помогла — поблагодарите разработчика.`;
}
function thanksHide() {
  S.ui.thanks_report = false; queueSave(null, 100);
  const b = $("sum-thanks"); if (b) b.remove();
}
