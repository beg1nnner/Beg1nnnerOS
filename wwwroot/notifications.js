const NOTIFS = []; let NOTIF_UNREAD = 0;
// Всплывающие сообщения: не больше 3 на экране (остальные — только в центре уведомлений),
// одинаковые склеиваются в «×N» с продлением таймера, наведение ставит на паузу, есть крестик и анимация ухода.
const TOAST_MAX = 3;
const REDUCED = matchMedia("(prefers-reduced-motion: reduce)");
function toastStack() {
  let st = $("toasts");
  if (!st) { st = document.createElement("div"); st.id = "toasts"; st.setAttribute("aria-live", "polite"); document.body.appendChild(st); }
  return st;
}
function toastClose(t) {
  if (!t || t.dataset.out) return;
  t.dataset.out = "1"; clearTimeout(t._tm);
  if (REDUCED.matches) return t.remove();
  t.classList.add("out"); setTimeout(() => t.remove(), 200);
}
function toastArm(t) { clearTimeout(t._tm); t._tm = setTimeout(() => toastClose(t), t._life); }
function toast(text, err, action) {
  text = safeMask(text);
  const key = (err ? "e:" : "i:") + text;
  // в центр уведомлений — всегда; повтор того же сообщения в течение минуты склеиваем
  const last = NOTIFS[0];
  if (last && last.key === key && Date.now() - last.ts < 60000) { last.n = (last.n || 1) + 1; last.ts = Date.now(); }
  else { NOTIFS.unshift({key, text, err: !!err, ts: Date.now(), n: 1}); if (NOTIFS.length > 40) NOTIFS.pop(); }
  if ($("ncenter") && $("ncenter").classList.contains("hidden")) NOTIF_UNREAD++;
  renderNotifs();
  const stack = toastStack();
  const live = [...stack.children].filter(x => !x.dataset.out);
  const same = live.find(x => x.dataset.key === key);
  if (same) {
    same._n++; same.querySelector(".t-n").textContent = "×" + same._n;
    same.classList.remove("bump"); void same.offsetWidth; same.classList.add("bump");
    if (!same.matches(":hover")) toastArm(same);
    return;
  }
  if (live.length >= TOAST_MAX) return;   // переполнение — сообщение уже лежит в центре уведомлений
  const t = document.createElement("div");
  t.className = "toast" + (err ? " err" : ""); t.dataset.key = key; t._n = 1;
  t.setAttribute("role", err ? "alert" : "status");
  t._life = action ? 8000 : err ? 6000 : 3500;
  t.innerHTML = `<i class="t-ic" aria-hidden="true">${err ? ICON.alert : ICON.check}</i><span class="t-tx"></span><b class="t-n"></b>`;
  t.querySelector(".t-tx").textContent = text;
  if (action) {
    const b = document.createElement("button"); b.className = "sm t-act"; b.textContent = tr(action.label);
    b.onclick = () => { toastClose(t); action.run(); }; t.appendChild(b);
  }
  const x = document.createElement("button"); x.className = "ib t-x"; x.innerHTML = ICON.x;
  x.title = tr("Закрыть"); x.setAttribute("aria-label", tr("Закрыть сообщение")); x.onclick = () => toastClose(t); t.appendChild(x);
  t.onmouseenter = () => clearTimeout(t._tm);
  t.onmouseleave = () => toastArm(t);
  t.addEventListener("focusin", () => clearTimeout(t._tm));
  stack.appendChild(t); toastArm(t);
}
