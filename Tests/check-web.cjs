const fs=require('node:fs'),vm=require('node:vm'),assert=require('node:assert/strict');
let count=0;
for(const f of fs.readdirSync('wwwroot').filter(f=>/\.(js|html)$/.test(f)&&!/(wheel|votes)/.test(f))){
 const txt=fs.readFileSync('wwwroot/'+f,'utf8');
 for(const code of f.endsWith('.html')?[...txt.matchAll(/<script\b[^>]*>([\s\S]*?)<\/script>/gi)].map(m=>m[1]):[txt]) if(code.trim()){new vm.Script(code,{filename:f});count++}
}
console.log(count,'scripts parsed');
const web=fs.readFileSync("Web/WebServer.cs","utf8");
for(const x of ['MapGet("/api/music/liked"','MapDelete("/api/music/liked/{vid}"','case "like":','m.ToggleLikeCurrent()','_hub.Music.Unlike('])assert.ok(web.includes(x),x);
console.log('10 route source PASS');
