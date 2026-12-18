const fs=require("fs"),html=fs.readFileSync("wwwroot/panel.html","utf8");
module.exports=html+"\n"+Array.from(html.matchAll(/<script src="\/static\/([^"]+)"/g),m=>fs.readFileSync("wwwroot/"+m[1],"utf8")).join("\n");
