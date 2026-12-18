const assert=require("node:assert/strict"),fs=require("node:fs"),vm=require("node:vm");
const read=f=>fs.readFileSync("wwwroot/"+f,"utf8");
let styles="",messages=[];
function node(){
  const children=[],classes=new Set();
  return {children,style:{setProperty(k,v){this[k]=v}},classList:{add(x){classes.add(x)},contains(x){return classes.has(x)}},
    dataset:{},appendChild(n){children.push(n)},append(...a){children.push(...a)}};
}
const ctx=vm.createContext({window:{},document:{head:{appendChild(n){styles=n.textContent}},createElement:node},
  visible:()=>true,colorFor:()=>"blue",cfg:{show_badges:true},chat:{appendChild(n){messages.push(n)}},trim(){},
  renderText(n,t){n.textContent=t}});
const c=vm.runInContext(read("creator.js")+"\nCreatorName;",ctx);
for(const v of ["Beg1nnner","beg1nnner","BEG1NNNER","@Beg1nnner"])assert.match(c.html(v),/Beg1nnner.*создатель/);
for(const v of ["Beg1nnnerOS","beg1nnner2","x_beg1nnner","Beg1nner","hey beg1nnner",null])assert(!c.is(v));
assert(!c.is("Beg1nnner","other"));
assert.equal(c.html("<img>"),"&lt;img&gt;");
assert.equal(c.systemText("https://twitch.tv/beg1nnner"),"https://twitch.tv/beg1nnner");
assert.match(c.systemText("Заказ: beg1nnner."),/создатель/);
assert.match(styles,/#ffd35a/i);
const el={textContent:"Заказ: beg1nnner · пауза"};
c.mark(el,"beg1nnner","beg1nnner");assert.match(el.innerHTML,/Заказ: .*создатель.* · пауза/);
const chat=read("chat.html");
vm.runInContext(chat.slice(chat.indexOf("function render(m)"),chat.indexOf("function remove(el)")),ctx);
ctx.render({name:"Beg1nnner",login:"beg1nnner",badges:["badge"],color:"#ff00ff",text:"hello"});
ctx.render({name:"Beg1nnner",login:"other",text:"Beg1nnner"});
const header=messages[0].children[0];
assert.equal(header.children[0].children[0].src,"badge");
assert.equal((header.children[1].innerHTML.match(/создатель/g)||[]).length,1);
assert.equal(messages[0].style["--uc"],"#FFD35A");
assert.equal(messages[1].children[0].children[0].innerHTML,undefined);
assert.equal(messages[1].children[2].textContent,"Beg1nnner");
ctx.window.I18N_LANG="en";assert.match(c.html("beg1nnner"),/>Creator</);
for(const f of ["panel","chat","overlay","dock","remote","wheel","events"])assert.equal(read(f+".html").split("/static/creator.js").length,2);
console.log("Creator display, login, badges, message isolation, escaping, EN, script links PASS");
