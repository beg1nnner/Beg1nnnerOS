// ---------- модели распознавания речи: одна карточка на «Субтитры», голосовые команды и мастер ----------
// Программа никогда не скачивает модель сама: загрузка начинается только по кнопке «Скачать» / «Продолжить» / «Повторить».
let MODELS = null, SP_T = null, SP_SEEN = null, SP_NEED = null;
const SP_HOSTS = ["sp-cap", "sp-vc", "wz-sp"];
const SP_SEL = {};      // хост → выбранные галочками модели
const SP_ADV = {};      // хост → открыт ли блок «Дополнительно»
const SP_SIG = {};
const SP_PURPOSE = {captions: "для субтитров", voice: "для голосовых команд"};
const fmtMb = n => n >= 1024 ? String(Math.round(n / 102.4) / 10).replace(".", ",") + " " + tr("ГБ") : Math.round(n) + " " + tr("МБ");
const spModel = id => MODELS && MODELS.models.find(m => m.id === id);
async function spLoad() {
  try { MODELS = await api("/models", undefined, undefined, {quiet: true}); } catch (e) { return; }
  spRenderAll();
}
function spRenderAll() { SP_HOSTS.forEach(h => { if ($(h)) spRender(h); }); spGate(); }
// что нужно этому месту: голосовым командам — модель для них, «Субтитрам» и мастеру — для субтитров
const spNeed = host => host === "sp-vc" ? "voice" : "captions";
function spOffer(host) {
  // рекомендуемые модели, которых ещё нет: своя — отмечена, для второй функции — предлагается галочкой
  const need = spNeed(host), other = need === "voice" ? "captions" : "voice";
  return [[need, MODELS.recommended[need], true], [other, MODELS.recommended[other], false]]
    .filter(([p, id], i) => { const m = spModel(id); return m && m.status !== "ready" && (i === 0 || !MODELS.ready[p]); })
    .filter((x, i, a) => a.findIndex(y => y[1] === x[1]) === i);
}
function spRender(host) {
  const box = $(host), M = MODELS; if (!box || !M) return;
  const dl = M.download, need = spNeed(host), ready = M.ready[need];
  const partial = M.models.filter(m => m.status === "partial"), corrupt = M.models.filter(m => m.status === "corrupt");
  const offer = spOffer(host);
  if (!SP_SEL[host]) SP_SEL[host] = new Set(offer.filter(o => o[2]).map(o => o[1]));
  const sel = [...SP_SEL[host]].filter(id => offer.some(o => o[1] === id));
  const sum = sel.reduce((a, id) => a + spModel(id).size_mb, 0);
  const kind = dl.active ? "dl" : dl.error ? "err" : partial.length ? "part" : corrupt.length && !ready ? "bad" : ready ? "ok" : "none";
  const sig = JSON.stringify([kind, M.models.map(m => [m.status, m.in_use, m.part_mb]), sel, M.free_mb, M.captions_model, M.voice_model, dl.id, dl.phase, dl.attempt, dl.queue, dl.error,
    getPath(S, "captions.engine"), getPath(S, "captions.model"), I18N_LANG]);
  if (SP_SIG[host] === sig) { spProgress(box); return; }
  SP_SIG[host] = sig;
  const head = `<div class="sp-h"><i class="sp-ic">${ICON.mic}</i><div class="grow"><h3>${tr("Распознавание речи")}</h3>
      <div class="small muted">${tr("Распознавание работает на вашем компьютере, без интернета. Нужно один раз скачать модель.")}</div></div>
      ${kind === "ok" ? `<span class="pill ok">${ICON.check}<span>${tr("Модель скачана")}</span></span>` : kind === "dl" ? `<span class="pill warn">${tr("Скачивается")}</span>` : ""}</div>`;
  let body = "";
  if (kind === "dl") {
    const q = dl.queue.length ? `${tr("Дальше")}: ${dl.queue.map(id => esc(spModel(id).name)).join(", ")}` : "";
    body = `<div class="sp-dl"><div class="row"><b class="grow" data-noi18n>${esc(dl.name)}</b><span class="small muted num" data-sp="txt"></span></div>
      <div class="bar u-h-8px u-mt-2" role="progressbar" aria-valuemin="0" aria-valuemax="100" aria-label="${esc(tr("Загрузка модели"))}" data-sp="bar"><i></i></div>
      <div class="row u-mt-2 u-fw-wrap"><span class="small muted grow" data-sp="note"></span><span class="small muted">${q}</span>
      <button class="sm" onclick="spCancel()">${tr("Отменить")}</button></div>
      <div class="small muted u-mt-1">${tr("Можно перейти в другой раздел — загрузка продолжится.")}</div></div>`;
  } else if (kind === "err") {
    body = `<div class="notice err">${ICON.alert}<div class="grow">${esc(tr(dl.error))}</div><button class="sm" onclick='spDownload(${JSON.stringify(dl.error_ids)})'>${ICON.refresh}<span>${tr("Повторить")}</span></button></div>`;
  } else if (kind === "part") {
    body = partial.map(m => `<div class="notice warn">${ICON.alert}<div class="grow"><b>${tr("Загрузка не завершена")}</b> — <span data-noi18n>${esc(m.name)}</span>: ${tr("скачано")} ${fmtMb(m.part_mb)} ${tr("из")} ${fmtMb(m.size_mb)}</div>
      <button class="sm primary" onclick='spDownload(["${m.id}"])'>${tr("Продолжить")}</button><button class="sm" onclick="spDelete('${m.id}', true)">${tr("Отменить")}</button></div>`).join("");
  } else if (kind === "bad") {
    body = corrupt.map(m => `<div class="notice err">${ICON.alert}<div class="grow">${tr("Модель повреждена — нужно скачать заново")}: <span data-noi18n>${esc(m.name)}</span></div>
      <button class="sm primary" onclick='spDownload(["${m.id}"])'>${ICON.download}<span>${tr("Скачать заново")}</span></button></div>`).join("");
  } else if (kind === "ok") {
    const use = spModel(need === "voice" ? M.voice_model : M.captions_model);
    body = `<div class="small">${tr("Используется")}: <b data-noi18n>${esc(use ? use.name : "")}</b></div>`
      + (offer.length ? `<div class="small muted u-mt-1">${offer.map(o => `${tr("Можно добавить")} <span data-noi18n>${esc(spModel(o[1]).name)}</span> ${tr(SP_PURPOSE[o[0]])} — ${tr("в «Дополнительно»")}`).join("; ")}</div>` : "");
  } else {
    body = `<div class="sp-offer">${offer.map(([p, id]) => { const m = spModel(id);
        return `<label class="sp-pick"><input type="checkbox" ${sel.includes(id) ? "checked" : ""} onchange="spPick('${host}', '${id}', this.checked)">
          <span class="grow"><b data-noi18n>${esc(m.name)}</b> <span class="muted">— ${tr(SP_PURPOSE[p])}${id.startsWith("vosk") ? ", " + tr("быстрее") : ""}</span></span><span class="num muted">${fmtMb(m.size_mb)}</span></label>`; }).join("")}</div>
      <div class="row u-mt-3 u-fw-wrap">
        <button class="primary" ${sel.length ? "" : "disabled"} onclick="spDownload([...(SP_SEL['${host}'] || [])])">${ICON.download}<span>${sel.length ? `${tr(sel.length > 1 ? "Скачать модели" : "Скачать модель")} (${fmtMb(sum)})` : tr("Выберите модель")}</span></button>
        <span class="small muted">${M.free_mb >= 0 ? `${tr("Свободно на диске")}: ${fmtMb(M.free_mb)}` : ""}</span></div>`;
  }
  box.innerHTML = head + `<div class="u-mt-3">${body}</div>` + spAdvanced(host);
  const det = box.querySelector("details"); if (det) det.ontoggle = () => { SP_ADV[host] = det.open; };
  spProgress(box);
}
function spProgress(box) {
  const dl = MODELS.download; if (!dl.active) return;
  const pct = dl.total_mb ? Math.min(100, dl.done_mb / dl.total_mb * 100) : 0;
  const bar = box.querySelector('[data-sp="bar"]'); if (bar) { bar.firstElementChild.style.width = pct.toFixed(1) + "%"; bar.setAttribute("aria-valuenow", Math.round(pct)); }
  const t = box.querySelector('[data-sp="txt"]');
  if (t) t.textContent = `${fmtMb(dl.done_mb)} ${tr("из")} ${fmtMb(dl.total_mb)}` + (dl.phase === "download" && dl.speed_kb ? ` · ${String((dl.speed_kb / 1024).toFixed(1)).replace(".", ",")} ${tr("МБ/с")}` : "");
  const n = box.querySelector('[data-sp="note"]');
  if (n) n.textContent = dl.phase === "verify" ? tr("Проверяю файл…") : dl.phase === "unpack" ? tr("Распаковываю…")
    : dl.attempt ? `${tr("Связь прервалась — повторная попытка")} ${dl.attempt} ${tr("из")} 3` : "";
}
function spAdvanced(host) {
  const M = MODELS, eng = getPath(S, "captions.engine") || "whisper", wm = getPath(S, "captions.model") || "base";
  const st = {ready: "скачана", downloading: "скачивается", queued: "в очереди", partial: "загрузка не завершена", corrupt: "повреждена", error: "ошибка", missing: ""};
  const rows = M.models.map(m => {
    const act = m.status === "ready" || m.status === "corrupt"
      ? `${m.status === "corrupt" ? `<button class="sm" onclick='spDownload(["${m.id}"])'>${tr("Скачать заново")}</button>` : ""}<button class="sm danger" onclick="spDelete('${m.id}')" aria-label="${esc(tr("Удалить модель"))} ${esc(m.name)}">${ICON.trash}<span>${tr("Удалить")}</span></button>`
      : m.status === "partial" ? `<button class="sm" onclick='spDownload(["${m.id}"])'>${tr("Продолжить")}</button>`
      : m.status === "downloading" || m.status === "queued" ? "" : `<button class="sm" onclick='spDownload(["${m.id}"])' aria-label="${esc(tr("Скачать модель"))} ${esc(m.name)}">${ICON.download}<span>${tr("Скачать")}</span></button>`;
    return `<tr><td><b data-noi18n>${esc(m.name)}</b>${m.in_use ? ` <span class="pill ok">${tr("используется")}</span>` : ""}<div class="small muted">${esc(tr(m.hint))}</div></td>
      <td class="num">${fmtMb(m.size_mb)}</td><td class="small ${m.status === "ready" ? "ok" : m.status === "corrupt" || m.status === "error" ? "u-c-err" : "muted"}">${st[m.status] ? tr(st[m.status]) : ""}</td><td class="sp-act">${act}</td></tr>`;
  }).join("");
  const wsel = M.models.filter(m => m.engine === "whisper").map(m => `<option value="${m.key}" ${m.key === wm ? "selected" : ""}>${esc(m.name)}</option>`).join("");
  return `<details class="sp-adv u-mt-3" ${SP_ADV[host] ? "open" : ""}><summary>${tr("Дополнительно")}</summary>
    <div class="row u-mt-3 u-fw-wrap u-ai-fend">
      <label class="f u-w-230px"><span>${tr("Движок для субтитров")}</span><select onchange="spSet('engine', this.value)">
        <option value="whisper" ${eng !== "vosk" ? "selected" : ""}>${tr("Точный · Whisper")}</option><option value="vosk" ${eng === "vosk" ? "selected" : ""}>${tr("Быстрый · Vosk")}</option></select></label>
      ${eng !== "vosk" ? `<label class="f u-w-230px"><span>${tr("Модель Whisper")}</span><select onchange="spSet('model', this.value)" data-noi18n>${wsel}</select></label>` : ""}
    </div>
    <div class="small muted u-mt-2">${tr("Whisper точнее, ставит знаки препинания и сам переводит на английский; Vosk быстрее и подходит для слабых ПК. Голосовые команды работают на любой скачанной модели, быстрее всего — на Vosk.")}</div>
    <div class="tbl-wrap u-mt-3"><table class="sp-tbl"><thead><tr><th scope="col">${tr("Модель")}</th><th scope="col">${tr("Размер")}</th><th scope="col">${tr("Состояние")}</th><th scope="col"><span class="sr-only">${tr("Действия")}</span></th></tr></thead>
      <tbody>${rows}</tbody></table></div></details>`;
}
function spPick(host, id, on) { SP_SEL[host] = SP_SEL[host] || new Set(); if (on) SP_SEL[host].add(id); else SP_SEL[host].delete(id); SP_SIG[host] = ""; spRender(host); }
function spSet(k, v) { S.captions[k] = v; queueSave(null, 150); setTimeout(spLoad, 900); }
async function spDownload(ids) {
  if (!ids || !ids.length) return;
  try { const r = await api("/models/download", {ids}); MODELS = r.state; } catch (e) {}
  spRenderAll(); spWatch();
}
async function spCancel() {
  if (!await confirmDlg({title: "Отменить загрузку модели?", text: "Скачанная часть будет удалена. Начать заново можно в любой момент.", okLabel: "Отменить загрузку", cancelLabel: "Продолжить загрузку", danger: 1})) return;
  try { MODELS = await api("/models/cancel", {}); } catch (e) {}
  setTimeout(spLoad, 700);
}
async function spDelete(id, partOnly) {
  const m = spModel(id); if (!m) return;
  if (!partOnly && !await confirmDlg({title: `Удалить модель «${m.name}»?`, text: `Освободится около ${fmtMb(m.disk_mb)}.`
      + (m.in_use ? " Она сейчас используется — функции, которые на ней работают, будут выключены." : "") + " Скачать её снова можно в любой момент.", okLabel: "Удалить", danger: 1})) return;
  try { const r = await api("/models/delete", {id}); MODELS = r.state; if (!partOnly) toast(r.message); await loadSettings(true); } catch (e) {}
  SP_HOSTS.forEach(h => SP_SIG[h] = ""); spRenderAll();
}
// переключатели неактивны, пока нет модели (уже включённый можно выключить)
function spGate() {
  const r = MODELS && MODELS.ready; if (!r) return;
  [["captions.enabled", "captions", r.captions], ["captions.voice.enabled", "voice", r.voice]].forEach(([path, k, ok]) => {
    const inp = document.querySelector(`[data-s="${path}"]`);
    if (inp) inp.disabled = !ok && !inp.checked;
    document.querySelectorAll(`[data-sp-need="${k}"]`).forEach(el => el.hidden = ok);
  });
}
// пока идёт загрузка и карточка на экране — обновляем чаще
function spWatch() {
  clearInterval(SP_T);
  SP_T = setInterval(() => {
    const visible = SP_HOSTS.some(h => $(h) && $(h).offsetParent);
    if (!visible) { clearInterval(SP_T); SP_T = null; return; }
    spLoad();
    if (MODELS && !MODELS.download.active && !MODELS.download.queue.length) { clearInterval(SP_T); SP_T = null; }
  }, 700);
}
function spOpen() {
  if (WZ.open && $("wz-sp")) return;
  go("captions");
  setTimeout(() => { const el = $("sp-cap"); if (!el) return;
    el.scrollIntoView({behavior: matchMedia("(prefers-reduced-motion: reduce)").matches ? "auto" : "smooth", block: "start"});
    el.classList.add("flash"); setTimeout(() => el.classList.remove("flash"), 1600);
    const b = el.querySelector("button.primary"); if (b) b.focus({preventScroll: true}); }, 350);
}
// из /state: индикатор в шапке, тост «Модель скачана», подсказка, если функцию пытались включить без модели
function spBrief(b) {
  if (!b) return;
  $("tb-dl").hidden = !b.active;
  if (b.active) {
    $("tb-dl-t").textContent = `${tr("Модель")} ${Math.round(b.pct * 100)}%`; $("tb-dl-p").style.width = Math.round(b.pct * 100) + "%";
    $("tb-dl").title = `${tr("Скачивается модель")} ${b.name}`; $("tb-dl").setAttribute("aria-label", $("tb-dl").title);
  }
  if (SP_SEEN === null) { SP_SEEN = b.seq; SP_NEED = b.need; return; }
  if (b.seq !== SP_SEEN) { SP_SEEN = b.seq; toast(`${tr("Модель скачана")}: ${b.done}`); spLoad(); }
  if (b.need !== SP_NEED) { SP_NEED = b.need; toast("Сначала скачайте модель распознавания", false, {label: "Открыть", run: spOpen}); }
}

// ---------- голосовые команды ----------
const VC_TITLES = {skip: "Следующий трек", pause: "Пауза", resume: "Продолжить", clip: "Сделать клип"};
function vcRender(c) {
  const v = c.voice; if (!v) return;
  const body = $("vc-cmds");
  if (body.dataset.sig !== JSON.stringify(v.commands.map(x => [x.key, x.on, x.custom]))) {
    const focused = document.activeElement && body.contains(document.activeElement) ? document.activeElement.id : "";
    body.innerHTML = v.commands.map(x => `<tr>
      <td><input type="checkbox" id="vc-on-${x.key}" ${x.on ? "checked" : ""} aria-label="${esc(tr("Включить команду"))} «${esc(tr(VC_TITLES[x.key] || x.title))}»" onchange="vcSet('${x.key}', 'on', this.checked)"></td>
      <td><b>${esc(tr(VC_TITLES[x.key] || x.title))}</b></td>
      <td><div class="vc-ph" data-noi18n>${x.phrases.map(p => `<span>${esc(p)}</span>`).join("")}</div></td>
      <td><input id="vc-cu-${x.key}" value="${esc(x.custom.join(", "))}" placeholder="${esc(tr("например: дальше, некст"))}" aria-label="${esc(tr("Свои фразы для команды"))} «${esc(tr(VC_TITLES[x.key] || x.title))}»" onchange="vcSet('${x.key}', 'custom', this.value)"></td></tr>`).join("");
    body.dataset.sig = JSON.stringify(v.commands.map(x => [x.key, x.on, x.custom]));
    if (focused && $(focused)) $(focused).focus();
  }
  const l = v.last;
  $("vc-last").innerHTML = !l ? `<span class="muted">${tr("пока ничего — скажите «бот, пауза»")}</span>`
    : `<q data-noi18n>${esc(l.text)}</q><div class="small ${l.command && !l.result.startsWith("ошибка") ? "ok" : "muted"} u-mt-1">`
      + (l.command ? `${esc(tr(VC_TITLES[l.command] || l.command))}${l.result ? " — " + esc(tr(l.result)) : ""}` : esc(tr(l.result))) + `</div>`;
  $("vc-level").style.width = Math.round((c.level || 0) * 100) + "%";
  $("vc-test").disabled = !!v.testing;
  $("vc-test").querySelector("span").textContent = v.testing ? `${tr("Слушаю…")} ${v.test_left}` : tr("Проверить микрофон");
}
function vcSet(key, what, val) {
  const v = S.captions.voice = S.captions.voice || {};
  if (what === "on") { v.off = v.off || {}; if (val) delete v.off[key]; else v.off[key] = true; }
  else { v.phrases = v.phrases || {}; v.phrases[key] = String(val).split(/[,;]/).map(x => x.trim()).filter(Boolean).slice(0, 20); }
  queueSave(null, 300);
}
async function vcTest() {
  try { await api("/voice/test", {}); toast("Проверка микрофона: 20 секунд, команды не выполняются"); capLoad(); } catch (e) {}
}
let VC_SEEN = null;
function vcToast(v) {
  if (VC_SEEN === null) { VC_SEEN = v ? v.id : 0; return; }
  if (!v || !v.result || v.id === VC_SEEN) return;
  VC_SEEN = v.id;
  toast(`${tr("Голосовая команда")}: ${tr(VC_TITLES[Object.keys(VC_TITLES).find(k => VC_TITLES[k] === v.title)] || v.title)} — ${tr(v.result)}`);
}
// ---------- загрузчики: ошибка → сразу в карточку ----------
[["loadAlerts", ["al-list"]], ["loadCommands", ["c-custom", "c-std"]], ["loadTimers", ["c-timers", "c-timers-mini"]], ["loadHistory", ["mh-list"]],
 ["loadLog", ["log"]], ["loadStats", ["ms-body"]], ["loadSettings", ["ev-list", "th-list"]]].forEach(([n, ids]) => skelGuard(n, ids));
