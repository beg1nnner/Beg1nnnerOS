const vm=require('node:vm'),fs=require('node:fs'),assert=require('node:assert/strict');
const html=require('./panel-source.cjs');
const read=(a,b)=>html.slice(html.indexOf(a),html.indexOf(b,html.indexOf(a)+1));
const S={music:{volume:60,play_mode:'auto'},alerts:{volume:80},ui:{language:'ru'},twitch:{sender:'streamer'}};
const requests=[];
const input={dataset:{s:'music.play_mode'},value:'manual',hasAttribute:()=>false};
const ctx={structuredClone,S,DEMO:{on:false},document:{querySelectorAll:s=>s==='[data-s]'?[input]:[]},api:async(path,body)=>{requests.push(body);return {}},loadSettings:async()=>{},poll(){},toast(){},$:()=>({classList:{contains:()=>true}})};
vm.createContext(ctx);
vm.runInContext(read('const setPath =','\n')+ '\n'+read('function collect()', 'function savedMark('),ctx);
(async()=>{
 await ctx.saveSettings(false);
 const json=JSON.stringify(requests[0]);
 console.log('settings body bytes',Buffer.byteLength(json));
 assert.deepEqual(JSON.parse(json),{music:{play_mode:'manual'}});
 console.log('07/08 partial POST PASS');
})().catch(e=>{console.error(e.message);process.exitCode=1});
