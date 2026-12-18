// ---------- Эфир ----------
let volBusy = 0;
const volumeWrites = {};
function setPanelVolume(kind, v) {
  if (DEMO.on || !S) return;
  S[kind].volume = v;
  if (BASE) BASE[kind].volume = v;
  const write = (volumeWrites[kind] || Promise.resolve()).then(() => {
    if (!DEMO.on && S[kind].volume === v) return api("/"+kind+"/volume",{volume:v});
  }).catch(()=>{}).finally(()=>{ if (volumeWrites[kind] === write) delete volumeWrites[kind]; });
  volumeWrites[kind] = write;
}
$("live-vol").oninput = e => { volBusy = Date.now(); $("live-volv").textContent = e.target.value; setPanelVolume("music", +e.target.value); };
let masterBusy = 0;
$("al-master").oninput = e => { masterBusy = Date.now(); $("al-masterv").textContent = e.target.value; setPanelVolume("alerts", +e.target.value); };
function card(title, value, cls, fix, note) {
  const tip = note ? ` title="${String(note).replace(/<[^>]+>/g, "").replace(/"/g, "&quot;")}"` : "";
  return fix ? `<button class="chip fix ${cls}"${tip} onclick="go('${fix[0]}','${fix[1] || ""}')"><i></i><span class="t">${title}</span><span class="v">${value}</span><span class="fx">Исправить</span></button>`
    : `<span class="chip ${cls}"${tip}><i></i><span class="t">${title}</span><span class="v">${value}</span></span>`;
}
function fmtKey(k) { return String(k || "").split("+").map(x => ({ctrl:"Ctrl", alt:"Alt", shift:"Shift", win:"Win", right:"→", left:"←", up:"↑", down:"↓", backspace:"Backspace", space:"Space"}[x.toLowerCase()] || (x.length === 1 ? x.toUpperCase() : x[0].toUpperCase() + x.slice(1)))).join("+"); }
function fillHotkeyHints() {
  document.querySelectorAll("kbd[data-hk]").forEach(k => k.textContent = S && S.hotkeys && S.hotkeys.enabled && S.hotkeys[k.dataset.hk] ? fmtKey(S.hotkeys[k.dataset.hk]) : "");
}
const AV_COLORS = ["#F59E0B", "#34D399", "#38BDF8", "#F472B6", "#A78BFA", "#FB923C", "#2DD4BF"];
function avColor(name) { let h = 0; for (const ch of String(name || "")) h = (h * 31 + ch.charCodeAt(0)) >>> 0; return AV_COLORS[h % AV_COLORS.length]; }
const ICO_MUSIC = '<svg class="ic" aria-hidden="true" width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round"><path d="M9 18V5l12-2v13"/><circle cx="6" cy="18" r="3"/><circle cx="18" cy="16" r="3"/></svg>';
let UPD_HIDE = "", UPD_NOTES = false, UPD_CHECKED = false;
function updNavClick() {
  const u = ST.update || {};
  if (u.installer) updInstall();
  else if (u.page) window.open(u.page, "_blank");
}
function renderUpdate(u) {
  if (!u) return;
  const bar = $("upd-bar"), notes = $("upd-notes");
  const show = u.available && (u.downloading || (!u.skipped && UPD_HIDE !== u.latest));
  bar.classList.toggle("hidden", !show);
  notes.classList.toggle("hidden", !(show && UPD_NOTES && u.notes));
  if (show) {
    const act = u.downloading
      ? `<div class="u-minw-220px"><div class="small">${esc(u.status)} ${u.progress}%</div><div class="bar u-m-2-0-0"><i style="width:${u.progress}%"></i></div></div>`
      : (u.installer ? `<button class="primary" onclick="updInstall()">${ICON.download}<span>Обновить${u.size_mb ? " (" + u.size_mb + " МБ)" : ""}</span></button>`
                     : `<a href="${esc(u.page)}" target="_blank" rel="noopener" class="u-fw-600">Открыть страницу релиза ${ICON.ext}</a>`)
        + (u.notes ? `<button class="sm" onclick="UPD_NOTES=!UPD_NOTES;renderUpdate(ST.update)">${UPD_NOTES ? "Скрыть" : "Что нового"}</button>` : "")
        + `<button class="sm" onclick="UPD_HIDE='${esc(u.latest)}';renderUpdate(ST.update)">Позже</button>`
        + `<button class="sm" onclick="updSkip('${esc(u.latest)}')">Пропустить версию</button>`;
    const html = `<div class="t"><b class="ic-tx">${ICON.party}<span>Доступна новая версия ${esc(u.latest)}</span></b><div class="muted small">У вас ${esc(u.current)}. Обновление установится в ту же папку, настройки сохранятся, программа перезапустится сама.</div></div>${act}`;
    if (bar.dataset.html !== html) { bar.innerHTML = html; bar.dataset.html = html; }
    if (UPD_NOTES && notes.dataset.v !== u.latest) { notes.textContent = u.notes; notes.dataset.v = u.latest; }
  }
  const st = u.available ? `доступна версия <b>${esc(u.latest)}</b>` + (u.skipped ? " (пропущена)" : "") : esc(u.status);
  $("upd-status").innerHTML = `Обновления: ${st}${u.checked_at ? ` <span class="muted">· проверено ${esc(u.checked_at)}</span>` : ""}`
    + (u.available && u.skipped && u.installer && !u.downloading ? ` <button class="sm" onclick="updInstall()">Всё-таки обновить</button>` : "");
  if (document.activeElement !== $("upd-auto")) $("upd-auto").checked = u.auto;
  // кнопка в боковом меню видна всегда, пока есть новая версия (даже после «Позже»)
  const nb = $("nav-upd");
  nb.classList.toggle("hidden", !u.available);
  if (u.available) {
    const html = u.downloading ? `<i class="spin" aria-hidden="true"></i>Обновление <span class="num">${u.progress}%</span><small>${esc(u.status)}</small>`
                               : `${ICON.download}Обновить<small>до версии ${esc(u.latest)}</small>`;
    if (nb.innerHTML !== html) nb.innerHTML = html;
    nb.disabled = !!u.downloading;
  }
  if (u.stale && u.auto && !UPD_CHECKED) { UPD_CHECKED = true; api("/update/check", {}).then(x => { ST.update = x; renderUpdate(x); }).catch(() => {}); }
  $("ver").textContent = "Версия " + u.current + (u.available ? " · есть " + u.latest : "");
}
async function updCheck() {
  try { const u = await api("/update/check", {}); ST.update = u; UPD_HIDE = ""; renderUpdate(u);
        toast(u.available ? "Доступна версия " + u.latest : "Обновления: " + u.status); } catch (e) {}
}
async function updInstall() {
  if (!await confirmDlg({title: "Установить обновление?", text: "Программа скачает новую версию, закроется на время установки и запустится снова. Настройки сохранятся.", okLabel: "Установить"})) return;
  try { ST.update = await api("/update/install", {}); renderUpdate(ST.update); } catch (e) {}
}
async function updSkip(v) {
  try { ST.update = await api("/update/skip", {version: v}); renderUpdate(ST.update); } catch (e) {}
}

// ---------- история треков ----------
let MH_T = null, MH_ITEMS = [];
// источник трека — линейная иконка с подписью для экранного диктора
const SRC_ICON = {youtube: `<i class="src-ic yt" title="YouTube">${ICON.youtube}</i>`, yandex: `<i class="src-ic ya" title="Яндекс Музыка">${ICON.yandex}</i>`,
  spotify: `<i class="src-ic sp" title="Spotify">${ICON.spotify}</i>`, manual: `<i class="src-ic mn" title="Добавлен вручную">${ICON.hand}</i>`,
  fallback: `<i class="src-ic fb" title="Резервный плейлист">${ICON.radio}</i>`};
function fmtLen(s) { s = Math.round(s || 0); return s ? Math.floor(s / 60) + ":" + String(s % 60).padStart(2, "0") : ""; }
function fmtWhen(ts) {
  const d = new Date(ts * 1000), today = new Date().toDateString() === d.toDateString();
  return (today ? "" : d.toLocaleDateString("ru-RU", {day: "2-digit", month: "2-digit"}) + " ") + d.toLocaleTimeString("ru-RU", {hour: "2-digit", minute: "2-digit"});
}
async function loadHistory(more) {
  if (!more) await loadLikedSet();
  const off = more ? MH_ITEMS.length : 0;
  const q = new URLSearchParams({scope: $("mh-scope").value, q: $("mh-q").value, fallback: $("mh-fb").checked ? "1" : "0", offset: off, limit: 50});
  let r; try { r = await api("/music/history?" + q); } catch (e) { return; }
  MH_ITEMS = more ? MH_ITEMS.concat(r.items) : r.items;
  $("mh-total").textContent = r.total ? `Треков: ${r.total}` : "";
  $("mh-list").innerHTML = MH_ITEMS.map((t, i) => `<tr><td class="small muted">${fmtWhen(t.ts)}</td>
      <td>${t.fallback ? SRC_ICON.fallback : (SRC_ICON[t.source] || "")}${t.url ? `<a href="${esc(t.url)}" target="_blank" rel="noopener">${esc(t.title)}</a>` : esc(t.title)}</td>
      <td>${t.fallback ? '<span class="muted small">резервный плейлист</span>' : CreatorName.html(t.requester || "—",t.login)}</td><td class="small muted">${fmtLen(t.duration)}</td>
      <td class="u-ta-right u-ws-nowrap">${t.vid ? `<button class="sm ${LIKED.has(t.vid) ? "liked" : ""}" title="Понравился — в резервный плейлист" aria-label="Понравился — в резервный плейлист" aria-pressed="${LIKED.has(t.vid)}" onclick="likeHist(${i}, this)">${LIKED.has(t.vid) ? ICON.heartFill : ICON.heart}</button>` : ""}
        <button class="sm" title="Добавить в очередь заново" onclick="requeue(${i}, this)">＋ В очередь</button></td></tr>`).join("")
    || `<tr><td colspan="5">${emptyBox("За этот период треков нет", "Выберите другой период или включите «Резервный плейлист» в фильтре.")}</td></tr>`;
  $("mh-more").classList.toggle("hidden", MH_ITEMS.length >= r.total);
}
// ---------- «лайки» ----------
let LIKED = new Set(), LIKED_ITEMS = [];
async function loadLikedSet() { try { LIKED_ITEMS = (await api("/music/liked")).items; LIKED = new Set(LIKED_ITEMS.map(x => x.vid)); return true; } catch (e) { return false; } }
async function likeNow() {
  try { const r = await api("/music/like", {}); toast(r.message); poll(); } catch (e) {}
}
async function likeHist(i, btn) {
  const t = MH_ITEMS[i]; if (!t || !t.vid) return;
  try {
    const r = await api("/music/like", {vid: t.vid, title: t.title, url: t.url, source: t.source, duration: t.duration, requester: t.requester});
    if (r.liked) LIKED.add(t.vid); else LIKED.delete(t.vid);
    btn.innerHTML = r.liked ? ICON.heartFill : ICON.heart; btn.setAttribute("aria-pressed", r.liked); btn.classList.toggle("liked", r.liked); toast(r.message);
  } catch (e) {}
}
async function openLiked() {
  if (!await loadLikedSet()) { toast(tr("Не удалось загрузить"),true,{label:tr("Повторить"),run:openLiked}); return; }
  const rows = LIKED_ITEMS.slice().reverse();
  modal(`<h3 class="u-mt-0">Понравившиеся треки <span class="num muted">${rows.length}</span></h3>
    <div class="muted small">Играют в резервном плейлисте, когда нет заказов (если включено «Играть и понравившиеся треки»).</div>
    <div id="liked-scroll"></div>
    <div class="u-ta-right u-mt-3"><button onclick="closeModal()">Закрыть</button></div>`);
  const box=$("liked-scroll");
  function paint(){
    const first=Math.max(0,Math.floor(box.scrollTop/56)-4);
    const last=Math.min(rows.length,first+20);
    const frag=document.createDocumentFragment();
    const spacer=n=>{const el=document.createElement("div");el.style.height=n*56+"px";frag.append(el);};
    spacer(first);
    for(const x of rows.slice(first,last)){
      const row=document.createElement("div");row.className="list-item";
      const link=document.createElement("a");link.className="grow";link.textContent=x.title+" · "+(x.requester||"")+" "+fmtWhen(x.ts);
      link.title=link.textContent;CreatorName.mark(link,x.requester,x.login,true);
      if(/^https?:\/\//i.test(x.url)){link.href=x.url;link.target="_blank";link.rel="noopener";}
      const btn=document.createElement("button");btn.className="sm danger";btn.textContent=tr("Убрать");
      btn.onclick=async()=>{btn.disabled=true;try{await api("/music/liked/"+encodeURIComponent(x.vid),undefined,"DELETE");LIKED.delete(x.vid);rows.splice(rows.indexOf(x),1);paint();poll();}catch{btn.disabled=false;}};
      row.append(link,btn);frag.append(row);
    }
    spacer(rows.length-last);
    if(!rows.length)frag.append(tr("Пока пусто"));
    box.replaceChildren(frag);
    box.parentElement.querySelector("h3 .num").textContent=rows.length;
  }
  box.onscroll=paint;paint();
}
/** Заказать трек из истории заново (как ручной заказ стримера). */
async function requeue(i, btn) {
  const t = MH_ITEMS[i]; if (!t) return;
  btn.disabled = true; btn.textContent = "…";
  try { const r = await api("/music/add", {query: t.url || t.title}); toast(r.message || "Трек добавлен в очередь"); btn.innerHTML = icTx("check", tr("В очереди")); }
  catch (e) { btn.disabled = false; btn.textContent = "＋ В очередь"; }
}
function copyHistory() {
  if (!MH_ITEMS.length) return toast("Список пуст");
  copy(MH_ITEMS.slice().reverse().map(t => `${fmtWhen(t.ts)} — ${t.title}${t.requester ? " (" + t.requester + ")" : ""}${t.url ? " " + t.url : ""}`).join("\n"));
  toast("Список треков скопирован");
}

let MUS_OBS = false, KEYS_SHOWN = false, WZ_AUTO = false;
