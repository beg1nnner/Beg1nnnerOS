// ---------- вход через Twitch по коду ----------
async function twLogin(kind) {
  if (!ST || !ST.ready.quick_login) return login(kind);   // быстрый вход недоступен — старый способ со своими ключами
  $("modal-body").innerHTML = `<h3 class="u-mt-0">${kind === "bot" ? "Вход аккаунтом бота" : "Вход через Twitch"}</h3><div id="dev-modal"></div>
    <div class="u-ta-right u-mt-4"><button onclick="api('/twitch/device-cancel',{});closeModal()">Закрыть</button></div>`;
  $("modal").classList.remove("hidden");
  deviceLogin(kind, "dev-modal", () => { closeModal(); });
}
let DEV_T = null;
async function deviceLogin(kind, box, onOk) {
  clearInterval(DEV_T);
  const el = $(box);
  el.innerHTML = '<div class="muted">Получаю код входа…</div>';
  let d;
  try { d = await api("/twitch/device/" + kind, {open: true}); }
  catch (e) { el.innerHTML = `<div class="err">Не удалось начать вход: ${esc(e.message || "")}</div>`; return; }
  const botNote = kind === "bot" ? `<div class="small u-m-2-0 u-c-warn">Важно: подтвердите вход <b>аккаунтом бота</b>. Если в браузере открыт аккаунт стримера — скопируйте ссылку и откройте её в режиме инкогнито (Ctrl+Shift+N).</div>` : "";
  el.innerHTML = `<div class="small">1. В браузере открылась страница Twitch. Если нет — <a href="${esc(d.uri)}" target="_blank" rel="noopener">откройте её</a>
      или <a href="#" onclick="copy('${esc(d.uri)}');return false">скопируйте ссылку</a>.</div>
    <div class="small u-mt-1">2. Проверьте, что на странице этот код, и нажмите «Активировать» и «Разрешить»:</div>
    <div class="devcode" data-secret>${esc(d.code)}</div>${botNote}
    <div class="small" id="${box}-st"><span class="muted ic-tx"><i class="spin" aria-hidden="true"></i><span>Жду подтверждения на Twitch…</span></span></div>`;
  DEV_T = setInterval(async () => {
    let s; try { s = await api("/twitch/device"); } catch (e) { return; }
    const st = $(box + "-st"); if (!st) { clearInterval(DEV_T); return; }
    if (s.status === "ok") { clearInterval(DEV_T); delete el.dataset.busy; st.innerHTML = `<b class="ok ic-tx">${ICON.check}<span>${esc(s.message)}</span></b>`; toast(s.message); await loadSettings(); poll(); setTimeout(() => onOk && onOk(), 900); }
    else if (s.status === "error" || s.status === "expired") {
      clearInterval(DEV_T);
      st.innerHTML = `<span class="u-c-err">${esc(s.message)}</span> <button class="sm" onclick="deviceLogin('${kind}','${box}',null)">Попробовать снова</button>`;
    } else if (s.status === "waiting") st.innerHTML = `<span class="muted ic-tx"><i class="spin" aria-hidden="true"></i><span>Жду подтверждения на Twitch… (код действует ещё ${Math.ceil(s.left / 60)} мин)</span></span>`;
  }, 2000);
}

// ---------- проверка связи с YouTube ----------
async function ytCheck(box) {
  const el = $(box); el.classList.remove("hidden");
  el.innerHTML = '<div class="chk"><span class="ic wait"><i class="spin" aria-hidden="true"></i></span><div>YouTube Doctor 2.0 · Проверяю сеть, загрузку, файл и вывод звука. Это может занять несколько минут…</div></div>';
  let r;
  try { r = await api("/tools/youtube-check", {}); } catch (e) { el.innerHTML = '<div class="err">Проверка не удалась</div>'; return; }
  el.innerHTML = r.steps.map(s => `<div class="chk"><span class="ic ${s.ok ? "ok" : "bad"}">${s.ok ? ICON.check : ICON.x}</span>
      <div><b>${esc(s.name)}</b> — ${esc(s.detail)}${s.advice ? `<div class="small muted u-mt-1">${esc(s.advice)}</div>` : ""}</div></div>`).join("")
    + `<div class="small u-mt-2 u-fw-600 ${r.ok ? "ok" : "warn"}">${esc(r.summary)}</div>`;
  if(r.report){
    const copy=document.createElement("button");copy.className="sm";
    copy.textContent="Скопировать отчёт разработчику";
    copy.onclick=async()=>{
      try{await navigator.clipboard.writeText(r.report);toast("Отчёт скопирован")}
      catch{const t=document.createElement("textarea");t.value=r.report;el.append(t);t.select();toast("Скопируйте выделенный текст")}
    };
    el.append(copy);
  }
}

// ---------- пульт с телефона ----------
// Отдельный маленький сервер в домашней сети: телефон сканирует QR-код и управляет музыкой, алертами и чатом.
let REMOTE = null;
async function openRemote() {
  modal(`<div class="row"><h3 class="u-m-0 grow">Пульт с телефона</h3><label class="switch">Включён <input type="checkbox" id="rm-on" onchange="remoteSet(this.checked)"></label></div>
    <p class="muted small">Управляйте музыкой, громкостью, паузой уведомлений, алертами и чатом с телефона — например, когда отошли от компьютера. Настройки и входы с телефона недоступны.</p>
    <div id="rm-body">${SKEL_HTML}</div>
    <div class="row u-mt-4 u-jc-fend"><button onclick="closeModal()">Готово</button></div>`);
  try { REMOTE = await api("/remote"); } catch (e) { $("rm-body") && ($("rm-body").innerHTML = ""); return; }
  renderRemote();
}
async function remoteSet(on, newKey) {
  try { REMOTE = await api("/remote", {enabled: on, new_key: !!newKey}); } catch (e) {}
  renderRemote();
  if (newKey) toast("Новый ключ создан — старые ссылки больше не работают");
}
function renderRemote() {
  const r = REMOTE, box = $("rm-body"); if (!r || !box) return;
  $("rm-on").checked = r.enabled;
  if (!r.enabled) { box.innerHTML = `<div class="notice">${ICON.info}<div>${tr("Пульт выключен. Включите его — появится QR-код для телефона.")}</div></div>`; return; }
  if (!r.running) { box.innerHTML = `<div class="notice err">${ICON.alert}<div>${tr("Пульт не запустился")}: ${esc(r.error || "")}</div></div>`; return; }
  if (!r.addresses.length) { box.innerHTML = `<div class="notice warn">${ICON.alert}<div>${tr("Компьютер не подключён к домашней сети — телефону не к чему подключиться. Проверьте Wi-Fi или кабель.")}</div></div>`; return; }
  const url = r.addresses[0];
  box.innerHTML = `<div class="rm-wrap"><div class="rm-qr" data-secret>${qrSvg(url, 200)}</div>
    <ol class="rm-steps small">
      <li>${tr("Подключите телефон к той же сети Wi-Fi, что и компьютер.")}</li>
      <li>${tr("Наведите камеру телефона на QR-код и откройте ссылку.")}</li>
      <li>${tr("Если Windows спросит про доступ к сети — разрешите для частных сетей.")}</li>
    </ol></div>
    <div class="rm-url"><code data-noi18n data-secret>${esc(url.replace(/k=.*/, "k=••••••"))}</code><button class="sm" onclick="copy(REMOTE.addresses[0])">${tr("Скопировать ссылку")}</button></div>
    ${r.addresses.length > 1 ? `<details class="u-mt-2"><summary class="small">${tr("Другие адреса этого компьютера")}</summary>${r.addresses.slice(1).map(a => `<div class="small mono u-mt-1" data-noi18n>${esc(a.replace(/k=.*/, "k=••••••"))}</div>`).join("")}</details>` : ""}
    <div class="notice u-mt-3">${ICON.lock}<div>${tr("В ссылке секретный ключ: не показывайте QR-код на стриме. Если ссылка попала к кому-то ещё — создайте новый ключ.")}
      <div class="u-mt-2"><button class="sm" onclick="remoteSet(true, true)">${tr("Новый ключ")}</button></div></div></div>`;
}

// ---------- проверка перед эфиром ----------
// Сводка всего, что нужно для стрима: вход, чат, события, источники OBS, звук, YouTube, донаты, место на диске.
// Ничего не меняет сама — у каждой проблемы кнопка, которая открывает нужное место.
async function openPrecheck() {
  modal(`<div class="row"><h3 class="u-m-0 grow">Проверка перед эфиром</h3><span id="pc-sum" class="pill"></span></div>
    <p class="muted small">Проверяем вход в Twitch, чат, события, источники в OBS, звук и YouTube. Ничего не меняется — только подсказки.</p>
    <div id="pc-list" class="pc-list">${SKEL_HTML}</div>
    <div class="row u-mt-4 u-jc-fend"><button onclick="openPrecheck()">Проверить снова</button><button class="primary" onclick="closeModal()">Готово</button></div>`);
  let x = {};
  try { await poll(); x = await api("/precheck"); } catch (e) {}
  const r = (ST && ST.ready) || {}, items = [];
  const add = (st, title, detail, fix) => items.push({st, title, detail, fix});
  const fx = (label, js) => ({label, js});
  // Twitch
  if (!r.streamer || !r.streamer.ok) add("err", "Вход в Twitch", "Аккаунт стримера не подключён — без него не работают чат, награды и события.", fx("Войти", "closeModal();go('settings')"));
  else if (r.streamer.missing_scopes && r.streamer.missing_scopes.length) add("warn", "Права Twitch", `Не хватает прав: ${r.streamer.missing_scopes.length}. Часть функций не заработает.`, fx("Войти заново", "closeModal();twLogin('streamer')"));
  else add("ok", "Вход в Twitch", r.streamer.login);
  // чат
  if (!r.sender || !r.sender.allow) add("warn", "Сообщения в чат", "Отправка сообщений выключена — бот будет молчать.", fx("Включить", "closeModal();go('settings')"));
  else if (!r.sender.ok) add("err", "Сообщения в чат", r.sender.error || "Отправитель не подключён.", fx("Настроить", "closeModal();go('settings')"));
  else add("ok", "Сообщения в чат", (r.sender.mode === "bot" ? tr("от бота") : tr("от стримера")) + (r.sender.login ? " · " + r.sender.login : ""));
  // события
  const failed = r.eventsub ? Object.keys(r.eventsub.failed || {}).length : 0;
  if (!r.eventsub || !r.eventsub.ok) add("err", "События Twitch", "Нет связи с EventSub: не придут сообщения чата, фолловы и награды.", fx("Журнал", "closeModal();go('live')"));
  else if (failed) add("warn", "События Twitch", `Не подключились: ${failed}. Обычно помогает повторный вход в Twitch.`, fx("Войти заново", "closeModal();twLogin('streamer')"));
  else add("ok", "События Twitch", "подключено");
  // награды
  if (r.rewards) add(/ошибк|нет|не /.test(r.rewards) ? "warn" : "ok", "Награды за баллы", r.rewards, /ошибк|нет|не /.test(r.rewards) ? fx("Музыка", "closeModal();go('music','orders')") : null);
  // OBS
  const obs = r.obs || {};
  add(obs.player ? "ok" : "warn", "Плеер «Сейчас играет» в OBS", obs.player ? "источник открыт" : "Источник не открыт в OBS — зрители не увидят трек.", obs.player ? null : fx("Адрес", "closeModal();go('music','overlay')"));
  if (x.alerts_on !== false) add(obs.alerts ? "ok" : "warn", "МедиаАлерты в OBS", obs.alerts ? "источник открыт" : "Источник /alerts не открыт в OBS — алерты не покажутся.", obs.alerts ? null : fx("Адрес", "closeModal();go('alerts')"));
  if (x.audio && x.audio.output === "obs") add(obs.music ? "ok" : "err", "Музыка в OBS", obs.music ? "источник открыт" : "Музыка выводится в OBS, но источник не открыт — будет тишина.", obs.music ? null : fx("Настроить", "closeModal();go('music','overlay')"));
  // звук
  if (x.audio) add(x.audio.found ? "ok" : "err", "Устройство вывода звука", x.audio.found ? (x.audio.custom ? "выбранное устройство на месте" : "системное по умолчанию") : "Выбранное устройство не найдено (отключены наушники?) — музыка пойдёт не туда.", x.audio.found ? null : fx("Выбрать", "closeModal();go('settings');document.querySelector('[data-t=s-snd]').click()"));
  // источники музыки
  if (x.yandex && x.yandex.enabled && !x.yandex.token) add("warn", "Яндекс Музыка", "Ссылки Яндекса включены, но токен не добавлен — такие заказы не сыграют.", fx("Добавить токен", "closeModal();go('settings')"));
  // донаты
  if (r.donationalerts && r.donationalerts.configured) add(r.donationalerts.ok ? "ok" : "warn", "DonationAlerts", r.donationalerts.ok ? "подключено" : (r.donationalerts.status || "нет связи"), r.donationalerts.ok ? null : fx("Открыть", "closeModal();go('events')"));
  // диск
  if (x.disk_free_gb >= 0) add(x.disk_free_gb < 1 ? "err" : x.disk_free_gb < 5 ? "warn" : "ok", "Место на диске", `${x.disk_free_gb} ${tr("ГБ свободно")}` + (x.disk_free_gb < 5 ? " — " + tr("музыка и запись могут не поместиться") : ""));
  // для справки
  const info = [];
  if (r.stream && r.stream.title) info.push(`${tr("Название")}: «${esc(r.stream.title)}»${r.stream.category ? " · " + esc(r.stream.category) : ""}`);
  if (x.timers_on !== undefined) info.push(`${tr("Таймеров включено")}: ${x.timers_on}`);
  if (x.mod_on !== undefined) info.push(`${tr("Фильтр спама")}: ${x.mod_on ? tr("включён") : tr("выключен")}`);
  if (ST && ST.update && ST.update.available) info.push(tr("Есть обновление программы — лучше поставить его после эфира"));
  // YouTube — дольше всего, добавляем строку-ожидание
  items.push({st: "wait", title: "Связь с YouTube", detail: "проверяю… (до 30 секунд)", id: "pc-yt"});
  const render = () => {
    const bad = items.filter(i => i.st === "err").length, warn = items.filter(i => i.st === "warn").length;
    $("pc-sum") && ($("pc-sum").className = "pill " + (bad ? "err" : warn ? "warn" : "ok"), $("pc-sum").textContent = bad ? `${tr("Проблем")}: ${bad}` : warn ? `${tr("Предупреждений")}: ${warn}` : tr("Всё готово"));
    if (!$("pc-list")) return;
    $("pc-list").innerHTML = items.map(i => `<div class="pc-it" data-st="${i.st}"><span class="pc-ic">${i.st === "wait" ? '<i class="spin" aria-hidden="true"></i>' : i.st === "ok" ? ICON.check : ICON.alert}</span>
        <div class="pc-tx"><b>${tr(i.title)}</b><span>${i.st === "ok" ? CreatorName.systemText(i.detail || "") : tr(i.detail || "")}</span></div>
        ${i.fix ? `<button class="sm" onclick="${i.fix.js}">${tr(i.fix.label)}</button>` : ""}</div>`).join("")
      + (info.length ? `<div class="pc-info">${info.map(t => `<span>${t}</span>`).join("")}</div>` : "");
  };
  render();
  const yt = items.find(i => i.id === "pc-yt");
  try {
    const y = await api("/tools/youtube-check", {});
    yt.st = y.ok ? "ok" : "err"; yt.detail = y.summary;
    if (!y.ok) yt.fix = fx("Подробнее", "closeModal();go('music','orders');setTimeout(()=>ytCheck('yt-check'),300)");
  } catch (e) { yt.st = "warn"; yt.detail = "Проверка не удалась"; }
  render();
}

// ---------- отчёт об ошибке ----------
async function saveReport() {
  try { const r = await api("/report", {}); toast("Отчёт сохранён на рабочий стол: " + r.name + ". Отправьте его в Telegram @Beg1nnner"); } catch (e) {}
}

// ---------- мастер первого запуска ----------
const WZ = { open: false, step: 0, sender: null };
const WZ_STEPS = ["twitch", "bot", "music", "speech", "obs"];
function openWizard(step) { WZ.open = true; WZ.step = step || 0; $("wizard").classList.remove("hidden"); wzRender(); }
async function closeWizard(done) {
  WZ.open = false; clearInterval(DEV_T); $("wizard").classList.add("hidden");
  if (done) { try { await api("/wizard", {done: true}); } catch (e) {} toast("Настройка завершена — удачного стрима!"); setTimeout(() => startTour(), 900); }
}
function wzGo(d) { WZ.step = Math.max(0, Math.min(WZ_STEPS.length - 1, WZ.step + d)); wzRender(); }
async function wzLang(l) {
  try { await api("/settings", {ui: {language: l}}); } catch (e) { return; }
  sessionStorage.setItem("wz-reopen", "1"); location.reload();
}
function wzRender() {
  const r = ST ? ST.ready : null, k = WZ_STEPS[WZ.step];
  const bars = WZ_STEPS.map((_, i) => `<i class="${i <= WZ.step ? "on" : ""}"></i>`).join("");
  let body = "";
  if (k === "twitch") {
    body = `<div class="row u-jc-fend u-gap-2 u-mb-n2" data-noi18n>
        <button class="sm ${(S && S.ui && S.ui.language === "en") ? "" : "primary"}" onclick="wzLang('ru')">Русский</button>
        <button class="sm ${(S && S.ui && S.ui.language === "en") ? "primary" : ""}" onclick="wzLang('en')">English</button></div>
      <h2 class="wz-h"><i class="wz-ic">${ICON.wave}</i>Добро пожаловать в Beg1nnnerOS</h2>
      <div class="muted">Пять коротких шагов — и всё готово к стриму. Шаг 1: вход в ваш аккаунт Twitch.</div>
      <div id="wz-tw" class="u-mt-4"></div>
      <div class="wz-demo"><span class="muted small">Сначала хотите посмотреть, как всё работает?</span><button class="sm" onclick="demoStart()">Показать на примере</button></div>`;
  } else if (k === "bot") {
    body = `<h2 class="wz-h"><i class="wz-ic">${ICON.chat}</i>От чьего имени писать в чат</h2>
      <div class="muted">Бот отвечает на команды, благодарит за фолловы и донаты.</div>
      <label class="opt"><input type="radio" name="wz-s" value="streamer" onchange="wzSender(this.value)"> <b>От моего аккаунта</b> — проще всего, ничего настраивать не нужно</label>
      <label class="opt"><input type="radio" name="wz-s" value="bot" onchange="wzSender(this.value)"> <b>Отдельный аккаунт-бот</b> — сообщения идут от бота (нужен второй аккаунт Twitch)</label>
      <div id="wz-bot" class="u-mt-2"></div>`;
  } else if (k === "music") {
    body = `<h2 class="wz-h"><i class="wz-ic">${ICON.music}</i>Музыка за баллы</h2>
      <div class="muted">Зрители заказывают треки с YouTube и Яндекс Музыки. Проверим, что YouTube доступен с вашего компьютера.</div>
      <div class="u-mt-4"><button onclick="ytCheck('wz-yt')">${ICON.pulse}<span>Проверить связь с YouTube</span></button></div>
      <div id="wz-yt" class="hidden u-mt-3"></div>
      <div class="small muted u-mt-3">Награды для заказа музыки создаются сами в разделе «Музыка». Там же можно включить резервный плейлист — он играет, когда заказов нет.</div>`;
  } else if (k === "speech") {
    body = `<h2 class="wz-h"><i class="wz-ic">${ICON.mic}</i>Субтитры и голосовые команды</h2>
      <div class="muted">Программа может выводить вашу речь субтитрами на стрим и слушаться голосовых команд («бот, пауза»). Для этого нужна модель распознавания — её можно скачать сейчас или позже в разделе «Субтитры».</div>
      <div class="sp sp-embed u-mt-3" id="wz-sp"></div>
      <div class="row u-mt-2"><span class="grow"></span><button class="sm" onclick="wzGo(1)">Пропустить</button></div>`;
  } else {
    body = `<h2 class="wz-h"><i class="wz-ic">${ICON.film}</i>Источники в OBS</h2>
      <div class="muted">В OBS: «Источники» → «+» → <b>«Браузер»</b> → вставьте адрес. Индикатор загорится зелёным, когда источник откроется в OBS.</div>
      <div id="wz-obs" class="u-mt-3"></div>`;
  }
  const last = WZ.step === WZ_STEPS.length - 1;
  $("wz-body").innerHTML = `<div class="wz-steps">${bars}</div>${body}
    <div class="wz-foot"><span class="small muted grow">Шаг ${WZ.step + 1} из ${WZ_STEPS.length}</span>
      <button class="sm" onclick="closeWizard(false)">Позже</button>
      ${WZ.step ? `<button onclick="wzGo(-1)">${ICON.back}<span>Назад</span></button>` : ""}
      ${last ? '<button class="primary cta" onclick="closeWizard(true)">Готово</button>' : `<button class="primary cta" onclick="wzGo(1)"><span>Далее</span>${ICON.next}</button>`}</div>`;
  if (k === "bot") {
    const cur = WZ.sender || (S && S.twitch ? S.twitch.sender : "streamer") || "streamer";
    const inp = document.querySelector(`input[name=wz-s][value=${cur}]`); if (inp) inp.checked = true;
  }
  if (k === "speech") { SP_SIG["wz-sp"] = ""; if (MODELS) spRender("wz-sp"); spLoad().then(() => { if (MODELS && MODELS.download.active) spWatch(); }); }
  wzRefresh(true);
}
function wzRefresh(force) {
  const r = ST ? ST.ready : null; if (!r || !WZ.open) return;
  const k = WZ_STEPS[WZ.step];
  if (k === "twitch") {
    const el = $("wz-tw"); if (!el) return;
    if (r.streamer.ok) { el.innerHTML = `<div class="chk"><span class="ic ok">${ICON.check}</span><div>Вход выполнен: <b>${CreatorName.html(r.streamer.login)}</b>. Нажмите «Далее».</div></div>`; return; }
    if (el.dataset.busy) return;
    if (r.quick_login) {
      el.innerHTML = `<button class="primary" onclick="this.parentNode.dataset.busy=1;deviceLogin('streamer','wz-tw',()=>{delete $('wz-tw').dataset.busy;wzRefresh(true)})">${ICON.key}<span>Войти через Twitch</span></button>
        <div class="small muted u-mt-2">Откроется страница Twitch с кодом — нужно только нажать «Разрешить». Ключи и регистрация приложения не нужны.</div>`;
    } else {
      el.innerHTML = `<div class="small">Для входа нужны ключи приложения Twitch. Откройте «Настройки → Ключи», вставьте Client ID и Client Secret (там есть инструкция), затем нажмите «Войти».</div>
        <div class="u-mt-3"><button class="primary" onclick="closeWizard(false);go('settings')">Открыть настройки</button></div>`;
    }
  } else if (k === "bot") {
    const el = $("wz-bot"); if (!el) return;
    const sel = (document.querySelector("input[name=wz-s]:checked") || {}).value;
    if (sel !== "bot") { el.innerHTML = ""; return; }
    if (r.bot.ok) { el.innerHTML = `<div class="chk"><span class="ic ok">${ICON.check}</span><div>Бот подключён: <b>${CreatorName.html(r.bot.login)}</b></div></div>`; return; }
    if (el.dataset.busy) return;
    el.innerHTML = `<button class="primary" onclick="this.parentNode.dataset.busy=1;deviceLogin('bot','wz-bot',()=>{delete $('wz-bot').dataset.busy;wzRefresh(true)})">${ICON.key}<span>Войти аккаунтом бота</span></button>`;
  } else if (k === "obs") {
    const el = $("wz-obs"); if (!el) return;
    const o = r.obs || {}, ov = (S && S.overlay) || {};
    const rows = [
      ["Плеер «Сейчас играет»", "/", `${ov.width || 800}×${ov.height || 200}`, o.player],
      ["Чат на экране", "/chat", "400×600", o.chat > 0],
      ["МедиаАлерты", "/alerts", "1920×1080, поверх всех", o.alerts > 0],
    ];
    if (S && S.music && S.music.output === "obs") rows.push(["Музыка в OBS", "/music-obs", "1×1, «Управлять аудио через OBS»", o.music]);
    el.innerHTML = rows.map(([n, path, size, on]) => `<div class="src-row"><div><b>${n}</b><div class="small muted"><code data-secret>${esc(base() + path)}</code> · размер ${size}</div></div>
      <button class="sm" onclick="copy(base()+'${path}')">Скопировать</button><span class="dot ${on ? "on" : "off"}">${on ? "● подключён" : "○ не найден"}</span></div>`).join("");
  }
}
async function wzSender(v) {
  WZ.sender = v;
  try { await api("/wizard", {sender: v}); if (S && S.twitch) S.twitch.sender = v; } catch (e) {}
  delete $("wz-bot").dataset.busy; wzRefresh(true);
}
function renderOut() {
  const sel = $("mus-out"); if (!sel) return;
  const obs = sel.value === "obs";
  $("out-app").classList.toggle("hidden", obs);
  $("out-obs").classList.toggle("hidden", !obs);
  $("mobs-url").textContent = base() + "/music-obs";
  $("obs-st").innerHTML = obs ? (MUS_OBS ? '<span class="u-c-ok">● OBS-плеер подключён</span>'
                                         : '<span class="u-c-warn">● OBS-плеер не открыт — музыка играет из программы</span>') : "";
}
