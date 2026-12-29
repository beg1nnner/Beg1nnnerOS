async function poll(pushed) {
  if (pushed) ST = pushed;
  else { try { ST = (await api("/state")); } catch (e) { return; } }
  const r = ST.ready, m = ST.music;
  // горячая клавиша меняет режим на сервере — подхватываем, если панель сама ничего не сохраняет
  if (!DEMO.on) { vcToast(ST.voice); spBrief(ST.models); }
  if (ST.support_url && SUPPORT_URL !== ST.support_url) { SUPPORT_URL = ST.support_url; document.querySelectorAll("[data-support]").forEach(a => a.href = SUPPORT_URL); }
  if (typeof ST.stream_safe === "boolean" && ST.stream_safe !== SAFE && !SAVE_T && !SAVING) { safeSet(ST.stream_safe); if (S && S.ui) S.ui.stream_safe = SAFE; }
  $("demo-cta").classList.toggle("hidden", DEMO.on || !!(r.streamer && r.streamer.ok));
  $("ver").textContent = "v" + ST.version;
  $("about-ver").textContent = "версия " + ST.version;
  renderUpdate(ST.update);
  const cards = [];
  if (!r.keys) cards.push(card("Ключи Twitch", "Не указаны", "err", ["settings"]));
  $("keys-quick").classList.toggle("hidden", !r.quick_login);
  if (r.quick_login && !KEYS_SHOWN) { KEYS_SHOWN = true; if (!(S && S.twitch && S.twitch.client_id)) $("keys-body").classList.add("hidden"); }
  $("tw-login-btn").textContent = r.streamer.ok ? "Войти в Twitch заново" : "Войти через Twitch";
  if (!WZ_AUTO && !r.wizard_done && !r.streamer.ok) { WZ_AUTO = true; openWizard(0); }
  if (sessionStorage.getItem("wz-reopen") && !WZ.open) { sessionStorage.removeItem("wz-reopen"); WZ_AUTO = true; openWizard(0); }
  if (WZ.open) wzRefresh();
  cards.push(card("Стример", r.streamer.ok ? CreatorName.html(r.streamer.login) : "Нет входа", r.streamer.ok ? (r.streamer.problem ? "warn" : "ok") : "err",
    r.streamer.ok && !r.streamer.problem && !r.streamer.missing_scopes.length ? null : ["settings"],
    r.streamer.problem || (r.streamer.missing_scopes.length ? "Не хватает прав — войдите заново" : "")));
  const sm = r.sender.mode === "bot" ? "Бот" : "Стример";
  cards.push(card("Отправитель сообщений", r.sender.ok ? `${sm}: ${CreatorName.html(r.sender.login)}` : (r.sender.allow ? `${sm}: не готов` : "Отправка выключена"),
    r.sender.ok ? (r.sender.error ? "warn" : "ok") : "err", r.sender.ok && !r.sender.error ? null : ["settings"], esc(r.sender.error)));
  const failed = Object.keys(r.eventsub.failed || {});
  cards.push(card("Чат и события (EventSub)", r.eventsub.ok ? "Подключено" : "Нет соединения", r.eventsub.ok ? (failed.length ? "warn" : "ok") : "err", null,
    failed.length ? "Недоступно: " + failed.map(x => x.replace("channel.", "")).join(", ") : ""));
  cards.push(card("Источник /alerts", r.alerts_source ? `Подключён (${r.alerts_source})` : "Не подключён", r.alerts_source ? "ok" : "warn",
    r.alerts_source ? null : ["alerts"], "Это соединение, а не видимость в сцене"));
  if (r.donationalerts.configured) cards.push(card("DonationAlerts", r.donationalerts.ok ? "Подключено" : "Нет соединения",
    r.donationalerts.ok ? "ok" : "err", r.donationalerts.ok ? null : ["events"], esc(r.donationalerts.status)));
  cards.push(card("Трансляция", r.stream.live ? "В эфире · " + r.stream.uptime : "Не в эфире", r.stream.live ? "ok" : "muted", null,
    esc([r.stream.title, r.stream.category].filter(Boolean).join(" · "))));
  cards.push(card("Награды за баллы", esc(r.rewards), /ошибк|нет|не /.test(r.rewards) ? "warn" : "ok", null));
  setHTML("ready", cards.join(""));
  const bad = cards.filter(x => /chip (fix )?(warn|err)/.test(x)).length, total = cards.filter(x => !/chip (fix )?muted/.test(x)).length;
  $("tb-health").classList.toggle("bad", bad > 0);
  $("tb-health").innerHTML = bad ? `<i></i>Требует внимания <b>${bad}</b>` : `<i></i>Всё в норме <b>${total}/${total}</b>`;
  $("tb-live").classList.toggle("hidden", !r.stream.live); $("tb-up").textContent = r.stream.live ? r.stream.uptime : "";
  // в программе статус эфира с таймером показывает заголовок окна
  const liveKey = r.stream.live ? "1" + r.stream.uptime : "0";
  if (HOSTED && liveKey !== window.LIVE_SENT) { window.LIVE_SENT = liveKey; try { chrome.webview.postMessage({type: "live", live: !!r.stream.live, uptime: r.stream.live ? r.stream.uptime : ""}); } catch (e) {} }
  $("nm-login").innerHTML = r.streamer.ok ? CreatorName.html(r.streamer.login) : "Нет входа";
  $("nm-av").textContent = r.streamer.ok ? r.streamer.login[0] : "?"; $("nm-av").classList.toggle("live", !!r.stream.live);
  $("nm-sub").textContent = r.streamer.ok ? (r.stream.live ? "Twitch · в эфире" : "Twitch · не в эфире") : "Войдите в «Настройках»";
  const c = m.current; window.LAST_CUR = c;
  $("np-title").textContent = c ? c.title : "—";
  // обложка: превью YouTube или обложка Яндекса; не загрузилась — остаются «кольца»
  const art = c && c.cover && !ART_BAD.has(c.cover) ? c.cover : "";
  if ($("np-art").dataset.src !== art) { $("np-art").dataset.src = art; if (art) $("np-art").src = "/api/cover?u=" + encodeURIComponent(art); }
  $("np-art").hidden = !art;
  npTint(art);
  $("np-like").querySelector("span").textContent = c && c.liked ? "В избранном" : "В избранное";
  $("np-paid").classList.toggle("hidden", !(c && c.paid));
  $("np-paid").title = tr(m.pay === "awaiting_staff" || (m.pay === "pending" && m.auto_confirm === false) ? "Подтвердите вручную в очереди наград Twitch" : m.pay === "settling" ? "Ожидается подтверждение Twitch" : m.pay === "manual" ? "Проверьте вручную на Twitch" : m.pay === "pending" ? "Баллы спишутся после 30 секунд воспроизведения" : m.pay === "refunded" ? "Баллы возвращены" : "Баллы списаны");
  window.MUS_Q = m.queue; window.MUS_BENCH = m.bench; window.MUS_AVG = m.avg_start;
  if (m.bench) benchRender(m.bench);
  $("np-like").classList.toggle("liked", !!(c && c.liked)); $("np-like").disabled = !c;
  // ничего не играет: вместо прочерка — пустое состояние, полоса прогресса скрыта, кнопки управления треком неактивны
  document.querySelector("#p-live .np").classList.toggle("idle", !c);
  ["np-pause", "np-skip", "np-block", "np-like"].forEach(id => $(id).disabled = !c);
  // трек не заиграл / сменилось устройство звука — сообщаем стримеру, а не пропускаем молча
  if (m.notice && m.notice.id !== window.MUS_NOTICE) {
    if (window.MUS_NOTICE !== undefined && m.notice.text && !DEMO.on) toast(m.notice.text, true);
    window.MUS_NOTICE = m.notice.id;
  }
  if (m.restored && !window.RESTORE_SHOWN) { window.RESTORE_SHOWN = true; toast(m.restored + " — заказы зрителей не потерялись"); }
  if ($("fb-liked-n")) $("fb-liked-n").textContent = m.liked_count ? `(${m.liked_count})` : "";
  $("np-who").textContent = c ? (c.requester ? "Заказ: " + c.requester : "Добавлен вручную") + (c.loading ? " · загрузка…" : c.paused ? " · пауза" : "")
    + (c.gain_db ? ` · громкость ${c.gain_db > 0 ? "+" : "−"}${Math.abs(c.gain_db).toFixed(1)} дБ` : "") + (c.in_obs ? " · играет в OBS" : "") : "";
  CreatorName.mark($("np-who"),c?.requester,c?.login);
  MUS_OBS = m.obs_connected; renderOut();
  if ($("fb-next").offsetParent && loadFbNext.version !== m.fallback_version) {
    loadFbNext.version = m.fallback_version;
    if (loadFbNext.pending) loadFbNext.dirty = true; else loadFbNext();
  }
  $("fb-status").textContent = m.fallback_status ? "Сейчас: " + m.fallback_status : "";
  $("np-bar").style.width = c && c.duration ? Math.min(100, c.position / c.duration * 100) + "%" : "0";
  $("np-pos").textContent = c ? fmt(c.position) : "";
  $("np-left").textContent = c && c.duration ? "−" + fmt(Math.max(0, c.duration - c.position)) : "";
  $("np-votes").textContent = c && m.votes ? `пропуск: ${m.votes} из ${m.votes_needed} голосов` : "";
  if (Date.now() - volBusy > 1500) { $("live-vol").value = m.volume; $("live-volv").textContent = m.volume; }
  if (Date.now() - masterBusy > 1500) { $("al-master").value = ST.alerts.volume; $("al-masterv").textContent = ST.alerts.volume; }
  setHTML("live-q", (m.queue.slice(0, 6).map((t, i) => { const col = avColor(t.requester);
    return `<div class="qrow"><span class="n">${String(i + 1).padStart(2, "0")}</span><span class="cv" style="color:${col}">${artImg(t) || ICO_MUSIC}</span>
    <span class="tt" data-noi18n title="${esc(t.title)}">${esc(t.title)}${t.priority === 3 ? `<span class="pill warn prio" title="${tr("Вне очереди")}">${ICON.zap}</span>` : ""}</span>
    <span class="who">${t.requester ? `<span class="av" style="background:${col}">${esc(t.requester[0])}</span><span data-noi18n>${CreatorName.html(t.requester,t.login)}</span>` : '<span class="muted">вручную</span>'}</span>
    <span class="d">${fmt(t.duration)}</span></div>`; }).join("") || emptyBox("Очередь пуста", "Зрители заказывают музыку за баллы канала. Трек можно добавить и вручную в «Музыке»."))
    + (m.queue.length > 6 ? `<div class="muted small u-p-2">…и ещё ${m.queue.length - 6}</div>` : ""));
  const qsec = m.queue.reduce((a, t) => a + (t.duration || 0), 0);
  $("live-qn").textContent = m.queue.length ? `${m.queue.length} · ${fmt(qsec)}` : "";
  $("nb-music").textContent = m.queue.length || "";
  setHTML("m-queue", m.queue.map((t, i) => `<tr><td class="num muted u-w-56px u-ws-nowrap">${String(i + 1).padStart(2, "0")}${t.priority === 3 ? `<span class="prio-ic" title="${tr("Вне очереди")}">${ICON.zap}</span>` : t.priority ? `<span class="prio-ic" title="${tr("Приоритет")}">${ICON.star}</span>` : ""}</td>
    <td><span class="u-d-flex u-ai-center u-gap-3"><span class="cv-sm" style="color:${avColor(t.requester)}">${artImg(t) || ICO_MUSIC}</span><a href="${esc(t.page_url)}" target="_blank" data-noi18n>${esc(t.title)}</a>${t.pay === "pending" ? `<span class="pill l" title="${esc(tr("Заказ за баллы канала"))}">${tr("баллы")}</span>` : ""}</span></td><td class="num muted">${fmt(t.duration)}</td>
    <td>${t.requester ? `<span class="u-d-inline-flex u-ai-center u-gap-2"><span class="av" style="background:${avColor(t.requester)}">${esc(t.requester[0])}</span><span data-noi18n>${CreatorName.html(t.requester,t.login)}</span></span>` : '<span class="muted">вручную</span>'}</td>
    <td class="row u-fw-nowrap"><button class="ib" title="Выше" aria-label="Переместить выше" onclick="api('/music/move',{id:'${t.id}',delta:-1})">${ICON.up}</button><button class="ib" title="Ниже" aria-label="Переместить ниже" onclick="api('/music/move',{id:'${t.id}',delta:1})">${ICON.down}</button>
    <button class="ib danger" onclick="qRemove('${t.id}')" title="${t.pay === "pending" ? "Удалить и вернуть баллы" : "Удалить"}" aria-label="${t.pay === "pending" ? "Удалить и вернуть баллы" : "Удалить"}">${t.pay === "pending" ? ICON.undo : ICON.trash}</button></td></tr>`).join("")
    || `<tr><td colspan="5">${emptyBox("Очередь пуста", "Зрители заказывают треки за баллы канала, или добавьте трек вручную выше.")}</td></tr>`);
  const nt = ST.next_timer;
  $("next-timer").innerHTML = nt ? `<span data-noi18n>${esc(nt.name)}</span> · <b class="mono u-bg-none u-p-0 u-c-fg">${fmt(nt.seconds)}</b>${nt.messages_left ? ` · ждёт ${nt.messages_left} сообщ.` : ""}` : 'таймеры — во время эфира';
  const pe = ST.paused_events;
  $("btn-pause-ev").querySelector("span").textContent = pe ? "Возобновить уведомления" : "Пауза уведомлений"; $("btn-pause-ev").classList.toggle("primary", pe);
  if ($("ev-pause-sw")) $("ev-pause-sw").checked = !!pe;
  $("alerts-q").textContent = `Алертов в очереди: ${ST.alerts.pending}` + (ST.alerts.current ? ` · показ: ${ST.alerts.current.name}` : "");
  // аккаунты в «Настройках»: без входа — только «Войти» и пояснение; со входом — аватар, ник, статус и тихое «Выйти»
  const miss = r.streamer.ok ? r.streamer.missing_scopes.length : 0;
  accState("acc-tw", r.streamer.ok, r.streamer.login);
  $("acc-streamer").innerHTML = miss ? `<span class="pill warn">не хватает прав: ${miss}</span>` : '<span class="pill ok">Подключён</span>';
  $("tw-login-btn").classList.toggle("hidden", r.streamer.ok && !miss);
  $("tw-login-btn").classList.toggle("primary", !r.streamer.ok || !!miss);
  $("tw-logout").classList.toggle("hidden", !r.streamer.ok);
  accState("acc-botbox", r.bot.ok, r.bot.login);
  $("acc-bot").innerHTML = '<span class="pill ok">Подключён</span>';
  const port = ST.port;
  $("al-url").textContent = base() + "/alerts"; $("dock-url").textContent = base() + "/dock";
}
const LOG_KINDS = {error:["Ошибка", "#fb7185"], skip:["Пропуск", "#fbbf24"], command:["Команда", "#60a5fa"], mod:["Модерация", "#f472b6"], event:["Событие", "#fbbf24"],
  timer:["Таймер", "#2dd4bf"], music:["Музыка", "#c4b5fd"], debug:["Диагностика", "#94a3b8"], alert:["Алерт", "#fb923c"], system:["Система", "#8a8a99"], youtube:["YouTube", "#f87171"], yandex:["Яндекс", "#facc15"]};
async function loadLog() {
  const items = await api("/log" + ($("log-kind").value ? "?kind=" + $("log-kind").value : ""));
  setHTML("log", items.slice().reverse().map(i => `<div class="kind-${i.kind} lg"><span class="k">${new Date(i.ts * 1000).toLocaleTimeString()}</span>
    <span class="lg-k"><i style="background:${LOG_KINDS[i.kind] ? LOG_KINDS[i.kind][1] : "var(--dim)"}"></i>${LOG_KINDS[i.kind] ? LOG_KINDS[i.kind][0] : esc(i.kind)}</span><span class="lg-t">${CreatorName.systemText(safeMask(i.text))}</span></div>`).join("") || emptyBox("Журнал пуст", "Здесь появятся заказы, события, команды и ошибки."));
}
async function sendChat() {
  const t = $("chat-msg").value.trim(); if (!t) return;
  await api("/chat/send", {text:t}); $("chat-msg").value = ""; toast("Отправлено в чат Twitch");
}
async function login(kind) {
  await flushSave();
  const r = await api("/auth/" + kind, {});
  if (!r.opened) window.open(r.url, "_blank");
  toast("Подтвердите доступ в браузере и вернитесь сюда");
  if (kind === "da") { let n = 0; const t = setInterval(async () => { await loadTools(); if (TOOLS?.donationalerts?.connected || ++n > 60) clearInterval(t); }, 2000); }
}

// ---------- Музыка ----------
async function manualAdd() {
  const q = $("m-add").value.trim(); if (!q) return;
  $("m-add-btn").disabled = true; $("m-add-btn").classList.add("busy");
  try { const r = await api("/music/add", {query:q}); toast(r.message); $("m-add").value = ""; }
  finally { $("m-add-btn").disabled = false; $("m-add-btn").classList.remove("busy"); poll(); }
}
$("m-add").onkeydown = e => { if (e.key === "Enter") manualAdd(); };
function fitOverlay() {
  if (!S) return;
  const f = $("ov-frame"), w = S.overlay.width, h = S.overlay.height, avail = Math.max(200, $("ov-wrap").clientWidth || 600);
  const k = Math.min(1, avail / w);
  f.style.width = w + "px"; f.style.height = h + "px"; f.style.transform = `scale(${k})`;
  $("ov-wrap").style.height = (h * k) + "px";
  f.src = "/?demo&t=" + Date.now();
  renderOverlayThemes();
}
