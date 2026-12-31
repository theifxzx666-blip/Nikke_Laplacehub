let syncLevel=200
for(let [k,z] of Object.entries(stats))D[k].role=['','火力型','防御型','辅助型'][z[3]]
let available=Object.keys(D),groups=firstGroups(),groupIdx=-1,enemyRounds=[0,0,0]
function firstGroups(){return [{name:'常用角色',ids:[]},{name:'特定角色',ids:[]}]}
function classification(k){let z=stats[k];return ({1:'极乐净土',2:'米西利斯',3:'泰特拉',4:'朝圣者',7:'反常'})[z[1]]+(z[2]&&z[1]!==4?' · 超标准':'')}
const starMax=u=>[0,0,2,3][stats[u.k][0]]
function bondMax(u,star){let z=stats[u.k];if(z[0]===1)return 0;return Math.min(z[1]===4||z[2]===1?40:30,(Math.min(star,starMax(u))+1)*10)}
function actualGrowth(u){
 let [st,co,bo]=u.growth??D[u.k].growth??[starMax(u),0,0]
 st=Math.min(st,starMax(u));let cap=bondMax(u,st)
 return [st,st===3?Math.min(7,co):0,cap===0?0:u.manualBond?Math.min(cap,Math.max(1,bo)):cap]
}
function normalizeAll(teams){
 for(let t of teams??[...state.flat(),...pool.flat(),...book.map(v=>[v.t])].flat())if(Array.isArray(t))for(let u of t)if(u){
  if(u.manual===undefined)u.manual=u.lv===1||u.lv!==400&&u.lv!==D[u.k].profile?.[0]&&u.lv!==syncLevel
  if(!u.manual)u.lv=syncLevel
  if(u.extra)delete u.extra.sync
 }
}
function followLevel(){snapshot();Object.assign(team()[p],{manual:false,lv:syncLevel});draw()}
function applyLimits(u,v,has){
 if(has('lv'))v.manual=true
 if(!v.manual)v.lv=syncLevel
 if(v.star>starMax(u))throw Error('该稀有度最多 '+starMax(u)+' 星')
 if(v.star<3&&v.core){if(has('core'))throw Error('仅三星 SSR 可升核心');v.core=0}
 if(has('bond')&&stats[u.k][0]===1)throw Error('R 角色不开放好感度');if(has('bond'))v.manualBond=true
 const max=bondMax(u,v.star)
 if(!v.manualBond||(!has('bond')&&v.bond>max)){v.bond=max;v.manualBond=false}
 if(v.bond>max)throw Error('当前突破的好感上限是 '+max)
 if(v.fav&&catalog.fav[v.fav]?.[2]&&v.bond<30)throw Error('先卸下专属品或提升好感至 30')
}
function fastOptions(){
 return '<div class="levelbar">存档同步 <b>Lv.'+syncLevel+'</b>　'+btn('恢复同步',"delete lab.patch.lv;lab.patch.manual=false;renderLab()",lab.patch.manual===false)+btn('好感全满',"delete lab.patch.bond;lab.patch.manualBond=false;renderLab()",lab.patch.manualBond===false)+'</div>'
}
function resolveMember(q){
 let original=lab.patch
 lab.patch={...original,...q.gear}
 try{return resolvePatch(q.u)}finally{lab.patch=original}
}
function gearChange(i,k,v){
 let q=lab.list[i];q.gear??={}
 if(v==='')delete q.gear[k];else q.gear[k]=isNaN(+v)?v:+v
}
function equipment(){
 let patch=lab.patch
 return gearShortcuts()+lab.list.map((q,i)=>{
 if(!lab.chosen.has(q))return ''
 lab.focus=q;lab.patch={...patch,...q.gear}
 let html=gearForm().replaceAll('changed(','gearChange('+i+',')
 lab.focus=null;lab.patch=patch
 return '<details class="gearPerson" '+(q===[...lab.chosen][0]?'open':'')+'><summary>队 '+(q.i+1)+'　P'+(q.k+1)+' · '+D[q.u.k].name+'　<small>'+D[q.u.k].role+'</small>'+personalSelect(i)+'</summary>'+html+'</details>'
 }).join('')
}
function enemyButton(i,z){return '<button class="enemyRound '+(i===z?'on':'')+'" onclick="enemyRounds[selected]='+i+';draw()" draggable="true" ondragstart="event.dataTransfer.setData(\'enemy\',\''+i+'\')" ondragover="event.preventDefault()" ondrop="enemyDrop(event,'+i+')">队 '+(i+1)+'</button>'}
function enemyDrop(e,i){e.preventDefault();let k=e.dataTransfer.getData('enemy');if(k===''||+k===i)return;snapshot();exchange(state[m][1],+k,i);exchange(labels(1),+k,i);enemyRounds[selected]=i;draw()}
function allowed(k){return available.includes(k)&&(groupIdx===-1||!groups[groupIdx]||groups[groupIdx].ids.includes(k))}
function poolbarDraw(){
 if(!groups[groupIdx])groupIdx=-1
 $('poolbar').innerHTML='<b>角色池</b>'+(ownedUnits.size?btn('已拥有 '+ownedUnits.size,'onlyOwned=!onlyOwned;library()',onlyOwned):'')+btn('全部 '+available.length,'groupIdx=-1;onlyOwned=false;library()',groupIdx===-1&&!onlyOwned)+groups.map((g,i)=>btn(esc(g.name)+' '+g.ids.filter(k=>available.includes(k)).length,'groupIdx='+i+';library()',i===groupIdx)).join('')+btn('管理分组','managePool()')
}

