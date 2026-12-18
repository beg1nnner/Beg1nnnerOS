// ---------- старт ----------
window.addEventListener("resize", () => { if (!$("p-music").classList.contains("hidden")) fitOverlay(); });
(async () => {
  await loadSettings(); await poll(); loadLog();
  if (S && S.ui && S.ui.wizard_done && !WZ.open) setTimeout(() => startTour(), 1500);
  wsState(); setInterval(() => { if (!WS_OK && !panelAsleep()) poll(); }, 1500);
  setInterval(()=>{if(!panelAsleep() && $("log").offsetParent)loadLog()},4000);
  loadLiveMetrics(); setInterval(()=>{if(!panelAsleep() && $("p-live").offsetParent)loadLiveMetrics()},15000);
  setInterval(() => { if (!panelAsleep() && $("p-chat").offsetParent) loadTimers(); }, 5000);
  const h = location.hash.slice(1); if (h && $("p-" + h)) go(h);
})();
