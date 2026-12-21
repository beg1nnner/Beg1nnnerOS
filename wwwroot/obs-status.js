(() => {
  if (!window.obsstudio) return;
  const name=document.currentScript.dataset.source;
  let active=null, visible=!document.hidden;
  function report(){
    const q=new URLSearchParams({name,active:active===null?"?":+active,visible:+visible});
    fetch("/api/source-status?"+q,{cache:"no-store"}).catch(()=>{});
  }
  window.addEventListener("obsSourceActiveChanged",e=>{active=!!e.detail.active;report()});
  window.addEventListener("obsSourceVisibleChanged",e=>{visible=!!e.detail.visible;report()});
  document.addEventListener("visibilitychange",()=>{visible=!document.hidden;report()});
  report();
  setInterval(report,4000);
})();
