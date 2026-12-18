const fs=require('node:fs'),vm=require('node:vm');
const html=require('./panel-source.cjs');
const read=(a,b)=>{const i=html.indexOf(a), j=html.indexOf(b,i+1);if(i<0||j<0)throw Error(a);return html.slice(i,j)};
const buttons=['player','blocks'].map(t=>({dataset:{t},classList:{toggle(_,v){this.on=v}},click(){this.onclick()}}));
buttons[0].classList.on=true;
const tabs={querySelectorAll:()=>buttons,parentElement:{querySelectorAll:()=>[]}};
const els={},requests=[],raw=[];
const S={music:{volume:60,play_mode:'auto'},alerts:{volume:80},ui:{}};
const ctx={S,document:{documentElement:{classList:{toggle(){}}},querySelectorAll:s=>s.startsWith('.tabs')?[tabs]:[],querySelector:s=>s.includes('.on')?buttons.find(b=>b.classList.on):buttons.find(b=>s.includes('"'+b.dataset.t+'"'))},
 history:{replaceState(){}},navMark(){},api:async(...a)=>{requests.push(a);return {items:[]}},apiRaw:async(...a)=>raw.push(a),DEMO:{on:false},SAFE:false,renderNotifs(){},loadLog:async()=>{},toast(){},clearTimeout,setTimeout,
 $:id=>els[id]??={setAttribute(){},dataset:{},offsetParent:{},classList:{contains:()=>false}}};
vm.createContext(ctx);
for(const [a,b] of [['const getPath =','\n',],['const setPath =','\n'],['function go(p, sub)','// ---------- настройки (data-s)'],['function collect()', 'function savedMark('],['let volBusy','function card('],['function safeInputs()', '// новые поля'],['async function loadFbNext()', 'function setHTML(']]) vm.runInContext(read(a,b),ctx);
function check(id,v){console.log(id,v?'PASS':'FAIL');if(!v)process.exitCode=1}
ctx.go('music');check('11',requests.length===1);
ctx.go('music','blocks');ctx.go('music',html.match(/go\('music','(\w+)'\);setTimeout\(\(\)=>\$\('m-add'/)[1]);check('12',buttons[0].classList.on);
els['live-vol'].oninput({target:{value:'17'}});els['al-master'].oninput({target:{value:'29'}});
const data=ctx.collect();check('07',data.music.volume===17&&data.alerts.volume===29);
ctx.DEMO.on=true;ctx.safeSet(true,true);check('06',raw.length===0);
