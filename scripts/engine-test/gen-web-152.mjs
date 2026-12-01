// Generates the 152-web-* cobweb scenarios: node scripts/engine-test/gen-web-152.mjs scripts/engine-test/scenarios
import fs from "node:fs";
const dir = process.argv[2];
const items = (extra=[]) => [{name:"Nightmare Pickaxe"},{name:"Bee Keeper"},{name:"Torch",count:50},...extra];
const box = [
  {x1:-22,y1:-22,x2:32,y2:74,tile:"Obsidian"},
  {x1:-20,y1:-20,x2:30,y2:72,clear:true},
  {x1:-20,y1:0,x2:30,y2:72,tile:"Stone"},
  {x1:-20,y1:-20,x2:30,y2:72,wall:"Stone"},
];
const clumps = [10,25,40];
function shaft(x1,x2,webCols,rope,depth=55,cl=clumps){
  const t=[...box,{x1,y1:0,x2,y2:depth,clear:true}];
  if (rope!==undefined) t.push({x1:rope,y1:-3,x2:rope,y2:55,tile:"Rope"});
  for (const r of cl) for (const c of webCols) t.push({x1:c,y1:r,x2:c,y2:r+2,tile:"Cobweb"});
  return t;
}
function sc(file,name,why,terrain,start,extra,target,expectWeb,result){
  const despawn = file.endsWith("-gun") ? { despawn: ["Bunny"] } : {};
  const s={name,why,anchor:{dx:-1300},terrain,setup:{clear_hostiles:true,clear_items:true,no_spawns:true,time:"noon",
    reveal_map:{x1:-20,y1:-20,x2:30,y2:72},...despawn,x:start.x,y:start.y,...(start.hang?{hang:true}:{}),clear_inventory:true,items:items(extra),life_max:400,life:400},
    settle_s:1,print_result:true,print_metrics:true,
    steps:[{method:"move_to",params:{x:target.x,y:target.y},timeout_s:180}],
    expect:{task:"succeeded",alive:true,near:{x:target.x,y:target.y,tol:2},metrics:{"move_to.webTicks":"<="+expectWeb},...(result?{result}:{})}};
  fs.writeFileSync(`${dir}/${file}.json`, JSON.stringify(s,null,1)+"\n");
}
const why="instance 0: 'move_to: 121 ticks wading through cobwebs (speed ~1/3; any swing breaks one)' in the main descent shaft from town every trip (also 268 ticks deeper): webs met in a fall/climb were waded, not cut";
sc("152-web-shaft-fall","cobweb shaft: move_to falls down a 2-wide shaft with web clumps at 3 depths",why,shaft(0,1,[0,1],undefined,23,[4,10,16]),{x:-6,y:-1},[],{x:0,y:23},260);
sc("152-web-shaft-climb","cobweb shaft: move_to climbs a 2-wide shaft with web clumps at 3 depths (builds platforms)",why,shaft(0,1,[0,1],undefined,23,[4,10,16]),{x:0,y:23},[{name:"Wood Platform",count:100}],{x:-6,y:-1},40);
sc("152-web-rope-down","cobweb rope: move_to rides an old rope down a 3-wide shaft with webs beside the rope at 3 depths",why,shaft(-1,1,[-1,1],0),{x:-6,y:-1},[],{x:0,y:55},100);
sc("152-web-rope-up","cobweb rope: move_to climbs an old rope up a 3-wide shaft with webs beside the rope at 3 depths",why,shaft(-1,1,[-1,1],0),{x:0,y:55},[],{x:-6,y:-1},40);
const gun=[{name:"Musket"},{name:"Musket Ball",count:100}];
// (the critter scene's Bunny survives it: the gun scenes remove any left over, or it would block every shot)
sc("152-web-shaft-fall-gun","cobweb shaft: move_to falls down a 2-wide shaft with web clumps at 3 depths, carrying a Musket (shoots the columns clear)",why,shaft(0,1,[0,1],undefined,23,[4,10,16]),{x:-6,y:-1},gun,{x:0,y:23},60,{webShots:">=1"});
sc("152-web-rope-down-gun","cobweb rope: move_to rides an old rope down a 3-wide shaft with webs beside the rope at 3 depths, carrying a Musket",why,shaft(-1,1,[-1,1],0),{x:-6,y:-1},gun,{x:0,y:55},30,{webShots:">=1"});
// corridor
const cor=[...box,{x1:-20,y1:-6,x2:30,y2:-4,tile:"Stone"}];
for (const c of [6,7,12,17,18,23,27,28]) cor.push({x1:c,y1:-1,x2:c,y2:-1,tile:"Cobweb"});
sc("152-web-floor-corridor","cobweb corridor: move_to walks a 3-tall corridor with webs on the floor row",why,cor,{x:-6,y:-1},[],{x:29,y:-1},20);
{
  // A Bunny at the bottom of the shaft: never shot (critters are never attacked); the pickaxe cuts as before.
  const f = `${dir}/152-web-shaft-fall-gun-critter.json`;
  const s = JSON.parse(fs.readFileSync(`${dir}/152-web-shaft-fall-gun.json`));
  s.name = "cobweb shaft: a Bunny at the bottom of the web-hung shaft: move_to never shoots down at it";
  s.setup.spawn = [{ npc: "Bunny", x: 0, y: 23 }];
  s.expect.metrics = { "move_to.webTicks": "<=260" };
  s.expect.result = { webShots: null };
  fs.writeFileSync(f, JSON.stringify(s, null, 1) + "\n");
}
