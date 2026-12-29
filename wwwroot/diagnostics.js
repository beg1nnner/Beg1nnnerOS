const revisions = [];
let historyKey="";
function openHistory(profile){
  const key=DEMO.on?"":"bos:history:v1:"+profile;
  if(historyKey===key)return;
  historyKey=key;
  revisions.length=0;
  try {
    const rows=JSON.parse(localStorage.getItem(key)||"[]");
    if(key) for(const row of rows.slice(0,50)){
      if(row.undo && typeof row.time==="string" && Array.isArray(row.keys) && row.keys.length &&
        row.keys.every(k=>typeof k==="string" && /^[\w.]+$/.test(k) && !/prototype|constructor|__proto__|secret|token|password|webhook|api_key/i.test(k)))
        revisions.push(row);
    }
  } catch {}
  renderHistory();
}
let lastMode = "", healthBusy = false, panelHidden = false;
function saveStatus(label) {
  $("save-status").textContent=tr(label);
}
function rememberRevision(undo) {
  if (!undo || DEMO.on) return;
  const keys=[];
  function walk(o,prefix=""){
    for(const [key,value] of Object.entries(o)){
      const path=prefix+key;
      if(/token|password|secret|webhook|api_key|expires_at|has_|bot_login|client_id/i.test(path)) {delete o[key];continue;}
      if(value && typeof value==="object"&&!Array.isArray(value)){
        walk(value,path+".");
        if(!Object.keys(value).length) delete o[key];
      } else keys.push(path);
    }
  }
  walk(undo);
  if(!keys.length) return;
  revisions.unshift({undo,keys,time:new Date().toLocaleString()});
  revisions.splice(50);
  renderHistory();
}
function renderHistory(){
  if(historyKey&&!DEMO.on)try{localStorage.setItem(historyKey,JSON.stringify(revisions));}catch{}
  $("pref-history").replaceChildren(...revisions.map((x,i)=>{
    const b=document.createElement("button");
    b.className="sm";
    b.textContent=x.time+" · "+x.keys.slice(0,3).join(", ");
    b.onclick=async()=>{
      if(DEMO.on||!await confirmDlg({title:tr("Вернуть настройки?"),text:x.keys.join(", ")}))return;
      await flushSave();
      if(revisions[i]!==x)return;
      const patch={};
      for(const row of revisions.slice(0,i+1))
        for(const key of row.keys) setPath(patch,key,getPath(row.undo,key));
      await api("/settings",patch);revisions.splice(0,i+1);UNDO=null;
      await loadSettings();renderHistory();saveStatus("Сохранено");
    };
    return b;
  }));
}
function settingEntries(){
  const entries=[];
  for(const el of document.querySelectorAll("main [data-s]")){
    const section=el.closest("main > section");
    if(!section || el.closest("[data-no-search]") || el.hasAttribute("data-secret") || el.type==="password" || el.type==="hidden")continue;
    const label=el.closest("label")?.cloneNode(true);
    label?.querySelectorAll("select,button,input,textarea,.seg").forEach(n=>n.remove());
    const t=label?.textContent.trim().slice(0,85)||el.dataset.s;
    entries.push({t,where:el.dataset.s,el,p:section.id.slice(2),sub:el.closest("[data-tab]")?.dataset.tab});
  }
  return entries;
}
function renderPins(){
  const items=settingEntries().filter(x=>!x.where.includes("password"));
  const select=$("pref-select");
  const old=select.value;
  select.replaceChildren(...items.map(x=>new Option(x.t+" · "+x.where,x.where)));
  if(old) select.value=old;
  const pins=Array.isArray(S?.ui?.pinned_fields)?S.ui.pinned_fields:[];
  $("pref-pins").replaceChildren(...items.filter(x=>pins.includes(x.where)).map(x=>{
    const b=document.createElement("button");
    b.className="sm";b.textContent="★ "+x.t;
    b.onclick=()=>{go(x.p,x.sub);setTimeout(()=>{x.el.scrollIntoView({block:"center"});x.el.focus();},60)};
    return b;
  }));
}
function togglePin(){
  if(!S || DEMO.on)return;
  const k=$("pref-select").value;
  if(!k)return;
  const pins=new Set(Array.isArray(S.ui.pinned_fields)?S.ui.pinned_fields:[]);
  if(pins.has(k))pins.delete(k);else pins.add(k);
  S.ui.pinned_fields=[...pins];renderPins();queueSave($("pref-select"),100);
}
function applyPerformance(){
  const mode=S?.ui?.performance||"standard";
  document.documentElement.dataset.performance=mode;
  document.documentElement.classList.toggle("compact-ui",!!S?.ui?.compact);
  if(lastMode&&mode!==lastMode) reconnectPanel();
  lastMode=mode;
  renderPins();
}
function panelAsleep(){return panelHidden||document.hidden}
function syncVisibility(){
  if(panelAsleep()){closePanelSocket();return;}
  wsState();healthRefresh();
}
document.addEventListener("visibilitychange",syncVisibility);
window.chrome?.webview?.addEventListener("message",e=>{
  if(e.data?.type==="visibility"){panelHidden=!e.data.visible;syncVisibility();}
});
async function healthRefresh(){
  if(healthBusy||panelAsleep()||!$("health-view").offsetParent||DEMO.on)return;
  healthBusy=true;
  const begin=performance.now();
  try{
    void consentInfo();
    const h=await api("/diagnostics");
    const on=x=>tr(x?"Подключён":"Не подключён");
    const metrics=[["Предзагрузка",h.ahead+" тр."],["CPU",h.cpu+"%"],["CPU системы",h.systemCpu+"%"],["RAM",h.ram+" MiB"],["WebView2 ∑",h.webRam+" MiB"],["OBS ∑",h.obsRam+" MiB"],["Авто",h.interval+" ms"],["Пик памяти",h.peak+" MiB"],["API",Math.round(performance.now()-begin)+" ms"],
      ["Twitch",on(h.twitch)],["OBS · "+tr("Плеер"),on(h.obs)],["SQLite",h.db],["Время работы",fmt(h.seconds)],
      ["Задержка цикла",h.lag+" ms"],["Перезапуски задач",h.restarts],["Ошибки",h.errors],["Пропуски журнала",h.dropped]];
    $("health-grid").replaceChildren(...metrics.map(([k,v])=>{
      const cell=document.createElement("div"),value=document.createElement("b");
      value.textContent=v;cell.append(tr(k),value);return cell;
    }));
    $("health-errors").textContent=(h.interrupted?tr("Предыдущая сессия завершилась неожиданно.")+"\n":"")+h.recent.map(x=>safeMask(x.text)).join("\n");
    const box=$("health-errors");
    const line=document.createElement("div");
    line.textContent="Stream Doctor · "+(h.advice.join(" · ")||"Замечаний нет");
    box.prepend(line);
    for(const text of [...h.sources.map(x=>x.name+" — "+x.status),...h.checks.map(x=>safeMask(x.title)+" — "+x.status)]){
      const row=document.createElement("div");row.textContent=text;box.append(row);
    }
    function repair(action,label){
      const b=document.createElement("button");b.className="sm";b.textContent=label;
      b.onclick=async()=>{b.disabled=true;try{await api("/doctor",{action});toast("Запрос выполнен");}finally{b.disabled=false;healthRefresh()}};
      box.append(b);
    }
    if(h.musicStats){
      const m=h.musicStats;
      for(const text of [
        "yt-dlp · "+h.ytVersion+" · Яндекс Музыка · "+h.ymStatus,
        "За сеанс · ошибки yt-dlp "+m.youtube+" · ошибки API Яндекса "+m.yandex,
        "Повторы yt-dlp "+m.retries+" · успешно "+m.recovered+" · замены "+m.fallback+" · без совпадений "+m.misses,
        m.last?"Последняя ошибка yt-dlp · "+safeMask(m.last):""
      ].filter(Boolean)){
        const row=document.createElement("div");row.textContent=text;box.append(row);
      }
      if(h.doctorHistory?.length){
        const history=document.createElement("pre");history.textContent=h.doctorHistory.join("\n");box.append(history);
      }
      if(!h.probing)repair("sources","Проверить yt-dlp и Яндекс");
    }
    if(h.reconnect)repair("twitch","Переподключить Twitch");
    if(h.checks.some(x=>x.status.startsWith("Ошибка")))repair("music","Повторить проверку");
  }catch{ $("health-errors").textContent=tr("Не удалось загрузить"); }
  finally{healthBusy=false;}
}
setInterval(healthRefresh,3000);
function mergeState(state,delta){
  for(const [k,v] of Object.entries(delta)){
    if(k==="__proto__"||k==="constructor"||k==="prototype")continue;
    if(v && typeof v==="object" && Object.hasOwn(v,"$replace")) state[k]=v.$replace;
    else if(v && typeof v==="object"&&!Array.isArray(v)&&state[k]&&typeof state[k]==="object"&&!Array.isArray(state[k]))mergeState(state[k],v);
    else state[k]=v;
  }
  return state;
}

let consentSignature="",consentBusy=false;
async function consentInfo(enabled){
  const card=$("analytics-card");
  if(!card||DEMO.on||consentBusy||card.contains(document.activeElement)&&enabled===undefined)return;
  consentBusy=true;
  const check=$("analytics-channel"),listing=$("analytics-listing");
  try{
    const s=await api("/analytics-consent",enabled===undefined?undefined:{enabled,channel:enabled&&check.checked,community:enabled&&$("analytics-community").checked,listing:enabled&&listing.checked?listing.value:""});
    $("passport-status").textContent=s.passportStatus||"";
    card.hidden=!s.origin;
    if(!s.origin)return;
    const key=JSON.stringify([s.origin,s.enabled,s.channel,s.ready,s.login,s.listed,s.community]);
    if(key!==consentSignature||enabled!==undefined){
      check.checked=s.channel;
      $("analytics-community").checked=s.community;
      listing.checked=s.listed;
      listing.value=s.login||"";
      $("analytics-login").textContent=s.login?"twitch.tv/"+s.login:"на канал Twitch";
    }
    listing.disabled=!s.login;
    consentSignature=key;
    check.disabled=!s.ready;
    $("analytics-origin").textContent=s.origin;
    $("analytics-state").textContent=(s.enabled?"Включено · ":"")+s.status+(s.enabled&&!s.tracks?" · Чтобы добавить счётчик треков, нажмите «Применить».":"");
    $("analytics-yes").disabled=s.pending;
    $("analytics-yes").textContent=s.enabled?"Применить":"Разрешить";
    $("analytics-no").hidden=!s.enabled&&!s.pending;
    $("analytics-yes").onclick=()=>consentInfo(true);
    $("analytics-no").onclick=()=>consentInfo(false);
  }catch{card.hidden=true}
  finally{consentBusy=false}
}

async function linkPassport(button){
  button.disabled=true;
  const output=$("passport-status");
  output.textContent="Открываем браузер…";
  try{
    const response=await api("/passport-link",{});
    output.textContent=response.status;
    for(let i=0;i<60;i++){
      await new Promise(resolve=>setTimeout(resolve,5000));
      const info=await api("/analytics-consent");
      output.textContent=info.passportStatus;
      if(info.passportStatus.startsWith("Подключено"))return;
    }
  }catch(e){output.textContent=e.message||"Повторите подключение"}
  finally{button.disabled=false}
}
