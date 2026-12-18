// ---------- диалоги подтверждения и ввода (вместо системных confirm/prompt) ----------
// Esc и клик по фону — отмена, Enter — подтверждение, Tab не выходит за пределы окна, фокус потом возвращается на кнопку.
function dlgOpen(build) {
  return new Promise(resolve => {
    const back = document.activeElement;
    const bg = document.createElement("div"); bg.className = "modal-bg dlg-bg";
    const box = document.createElement("div"); box.className = "modal dlg"; box.setAttribute("role", "dialog"); box.setAttribute("aria-modal", "true");
    bg.appendChild(box); document.body.appendChild(bg);
    let done = false;
    const finish = v => {
      if (done) return; done = true;
      document.removeEventListener("keydown", onKey, true);
      const out = () => { bg.remove(); if (back && back.isConnected) back.focus({preventScroll: true}); };
      if (REDUCED.matches) out(); else { bg.classList.add("out"); setTimeout(out, 160); }
      resolve(v);
    };
    const api = build(box, finish);
    const focusables = () => [...box.querySelectorAll("button, input, textarea, select, [tabindex]:not([tabindex='-1'])")].filter(e => !e.disabled);
    function onKey(e) {
      if (e.key === "Escape") { e.preventDefault(); e.stopPropagation(); finish(api.cancel()); }
      else if (e.key === "Enter" && !e.shiftKey && e.target.tagName !== "TEXTAREA" && !(e.target.tagName === "BUTTON" && e.target !== api.ok)) { e.preventDefault(); finish(api.accept()); }
      else if (e.key === "Tab") {
        const f = focusables(); if (!f.length) return;
        const i = f.indexOf(document.activeElement);
        if (e.shiftKey && (i <= 0)) { e.preventDefault(); f[f.length - 1].focus(); }
        else if (!e.shiftKey && i === f.length - 1) { e.preventDefault(); f[0].focus(); }
      }
    }
    document.addEventListener("keydown", onKey, true);
    bg.addEventListener("mousedown", e => { if (e.target === bg) finish(api.cancel()); });
    box.querySelector("[data-cancel]").onclick = () => finish(api.cancel());
    api.ok.onclick = () => finish(api.accept());
    setTimeout(() => (api.focus || api.ok).focus(), 30);
  });
}
function dlgHead(box, o) {
  const id = "dlg-t" + Date.now();
  box.setAttribute("aria-labelledby", id);
  box.innerHTML = `${o.danger ? `<div class="dlg-ic" aria-hidden="true">${ICON.alert}</div>` : ""}<h3 id="${id}"></h3>${o.text ? '<p class="dlg-tx"></p>' : ""}<div class="dlg-body"></div>
    <div class="dlg-acts"><button type="button" data-cancel></button><button type="button" class="${o.danger ? "danger solid" : "primary"}" data-ok></button></div>`;
  box.querySelector("h3").textContent = tr(o.title || "Подтвердите действие");
  if (o.text) box.querySelector(".dlg-tx").textContent = tr(o.text);
  box.querySelector("[data-cancel]").textContent = tr(o.cancelLabel || "Отмена");
  box.querySelector("[data-ok]").textContent = tr(o.okLabel || "OK");
  return box.querySelector("[data-ok]");
}
/** Подтверждение: confirmDlg({title, text, okLabel, cancelLabel, danger}) → Promise<boolean>. */
function confirmDlg(o) {
  return dlgOpen((box) => {
    const ok = dlgHead(box, o);
    // у опасного действия фокус по умолчанию — на «Отмене», чтобы случайный Enter ничего не удалил
    return {ok, accept: () => true, cancel: () => false, focus: o.danger ? box.querySelector("[data-cancel]") : ok};
  });
}
/** Ввод строки: promptDlg({title, text, value, placeholder, okLabel, password, readonly}) → Promise<string|null>. */
function promptDlg(o) {
  return dlgOpen((box) => {
    const ok = dlgHead(box, o);
    const inp = document.createElement(o.multiline ? "textarea" : "input");
    if (o.password) inp.type = "password";
    inp.value = o.value || ""; inp.placeholder = o.placeholder ? tr(o.placeholder) : "";
    inp.readOnly = !!o.readonly; inp.setAttribute("aria-label", tr(o.title || ""));
    box.querySelector(".dlg-body").appendChild(inp);
    if (o.readonly) setTimeout(() => inp.select(), 40);
    return {ok, accept: () => inp.value, cancel: () => null, focus: inp};
  });
}
function renderNotifs() {
  if (!$("nc-list")) return;
  $("tb-bell-n").textContent = NOTIF_UNREAD > 9 ? "9+" : (NOTIF_UNREAD || "");
  $("nc-list").innerHTML = NOTIFS.map(n => `<div class="nc-it ${n.err ? "err" : ""}"><i></i><span>${esc(safeMask(n.text))}${n.n > 1 ? ` <b class="nc-n">×${n.n}</b>` : ""}</span><small>${new Date(n.ts).toLocaleTimeString("ru-RU", {hour: "2-digit", minute: "2-digit"})}</small></div>`).join("")
    || '<div class="muted small u-p-4">Пока ничего — здесь сохраняются все всплывающие сообщения и ошибки.</div>';
}
function toggleNotifs(e) {
  e.stopPropagation();
  const nc = $("ncenter"); nc.classList.toggle("hidden");
  if (!nc.classList.contains("hidden")) { NOTIF_UNREAD = 0; renderNotifs(); }
}
document.addEventListener("click", e => { const nc = $("ncenter"); if (nc && !nc.classList.contains("hidden") && !e.target.closest(".tb-bell-w")) nc.classList.add("hidden"); });
function copy(text) { navigator.clipboard.writeText(text).then(() => toast(tr("Скопировано: ") + text), () => promptDlg({title: "Скопируйте вручную", text: "Не получилось записать в буфер обмена — выделите текст и нажмите Ctrl+C.", value: text, readonly: true, okLabel: "Готово"})); }
const getPath = (o, p) => p.split(".").reduce((a, k) => a == null ? a : a[k], o);
const setPath = (o, p, v) => { const ks = p.split("."); const last = ks.pop(); ks.reduce((a, k) => a[k] ??= {}, o)[last] = v; };
