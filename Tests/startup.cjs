const vm=require('vm'),fs=require('fs');
function t(){}
const fake=new Proxy(t,{get(o,k){if(k===Symbol.toPrimitive)return ()=>"";if(k===Symbol.iterator)return [][Symbol.iterator].bind([]);if(k=='querySelectorAll')return ()=>[];if(k=='value'||k=='textContent'||k=='innerHTML')return '';if(k=='then')return undefined;return fake},apply:()=>fake,construct:()=>fake});
let ctx={console,document:fake,MutationObserver:fake,ResizeObserver:fake,location:{search:'',origin:'http://localhost:8080',hash:''},navigator:{},history:fake,addEventListener:t,localStorage:fake,sessionStorage:fake,requestAnimationFrame:t,URLSearchParams,fetch:()=>new Promise(()=>{}),performance,setTimeout:t,setInterval:t,clearTimeout:t,clearInterval:t,matchMedia:fake,XMLHttpRequest:fake,Image:fake,Event:fake,Option:fake,FormData:fake};
ctx.window=ctx;vm.createContext(ctx);
for(const [,f] of fs.readFileSync("wwwroot/panel.html","utf8").matchAll(/<script src="\/static\/([^"]+)"/g)) {
 try{vm.runInContext(fs.readFileSync("wwwroot/"+f,"utf8"),ctx,{filename:f,timeout:500})}catch(e){console.error(e.stack.slice(0,440));process.exit(1)}
}
console.log("Initial scripts loaded");
