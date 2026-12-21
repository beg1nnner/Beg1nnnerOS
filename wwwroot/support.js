(() => {
  if(!["localhost","127.0.0.1","[::1]"].includes(location.hostname)){
    $("support-box").classList.add("hidden");
    return;
  }
  let seq=0;
  async function refresh(action) {
    const current=++seq;
    $("support-box").classList.toggle("hidden",DEMO.on);
    if(DEMO.on){$("support-request").classList.add("hidden");return;}
    if(!action && document.hidden)return;
    try {
      const s=await api("/creator-support",action?{action}:undefined);
      if(current!==seq || DEMO.on)return;
      $("support-status").textContent=!s.enabled?"Отключено":s.seconds?
        "Расширенный доступ · осталось "+Math.ceil(s.seconds/60)+" мин.":"Базовые команды включены";
      $("support-log").textContent=s.journal.slice().reverse().map(x=>
        new Date(x.ts*1000).toLocaleTimeString()+" · "+x.text).join("\n")||"Запросов пока нет";
      $("support-request").classList.toggle("hidden",!(s.request||s.report));
      $("support-prompt").textContent=s.report?
        "Beg1nnner запросил отчёт · "+(s.endpoint||"Адрес сервера не настроен"):
        "Beg1nnner запросил расширенную диагностику. Ответы будут видны в чате Twitch.";
      const show={on:!s.enabled,off:s.enabled,grant:s.request,report:s.report&&s.endpoint,revoke:s.request||s.seconds};
      document.querySelectorAll("[data-support]").forEach(b=>b.classList.toggle("hidden",!show[b.dataset.support]));
    } catch {
      $("support-status").textContent="Не удалось обновить состояние поддержки";
      $("support-request").classList.add("hidden");
    }
  }
  document.querySelectorAll("[data-support]").forEach(b=>b.onclick=()=>refresh(b.dataset.support));
  document.addEventListener("visibilitychange",()=>refresh());
  setInterval(()=>refresh(),4000);
})();
