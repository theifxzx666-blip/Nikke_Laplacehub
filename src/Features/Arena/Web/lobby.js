let champBot=0,home=true,active=0,selected=0,def=false,round=0,dragRound=null
let botNames=['白夜','极光','黑潮','我方防守']
const compositions=['诺雅防线','红莲速攻','双兔联动','灰姑娘反击','校园组合']
let pool=Array.from({length:4},(_,b)=>nums.map((n,z)=>b?Array.from({length:n},(_,i)=>seeds[(i+b+1)%5].map(unit)):state[z][1]))
let names=nums.map((n,z)=>[state[z][0],...pool.map(v=>v[z])].map(ts=>ts.map(t=>compositions[seeds.findIndex(row=>row.every((k,i)=>t[i]?.k===k))]||'自定义队伍')))
const labels=(side=s)=>names[m][side?active+1:0]
const exchange=(a,i,j)=>{[a[i],a[j]]=[a[j],a[i]]}
function sync(){state.forEach((pair,i)=>pool[active][i]=pair[1])}
function bind(b){sync();active=b;if(b<3)selected=b;state.forEach((pair,i)=>pair[1]=pool[b][i])}
function pack(){sync();return {useChampionFinal,finalRecord,seasonRules,reserveGear,groups,available,enemyRounds,roles,sets,champBot,training,state,book,rookie,pool,names,botNames,active,selected,m,s,r,p,def,round}}
function restore(v){({useChampionFinal=false,finalRecord=null,seasonRules=testDefaults(),reserveGear={},groups=firstGroups(),available=keys.slice(),enemyRounds=[0,0,0],roles={},sets=defaultSets(),champBot=v.selected,training=initialTraining(),state,book,rookie,pool,names,botNames,active,selected,m,s,r,p,def,round}=v);normalizeAll();sync();peek=null}
try{let saved=JSON.parse(localStorage.getItem('arena191v2'));if(saved){restore(saved);bind(selected)}}catch{}
function snapshot(){historyStack.push(copy(pack()));if(historyStack.length>40)historyStack.shift()}
function undo(){if(historyStack.length){restore(historyStack.pop());if(home)bind(selected);draw();say('已撤销，保存后生效')}}
function saveAll(){try{persist();say('已保存本地草稿 · 未写入游戏');return true}catch{say('无法写入浏览器存储，仅保留在内存');return false}}
function finish(){if(saveAll())toLobby(m)}
function toLobby(z){if(!home&&s===1&&active<3&&m===1)enemyRounds[active]=r;if(z!==m){round=0;def=false}else if(!home){round=m?(s===1&&active<3&&m===1?round:r):0;def=active===3&&s===1}
 bind(z===2?champBot:selected);m=z;home=true;s=0;r=m?round:rookie;peek=null;draw()}
function pick(b){if(m===2){if(![0,1,2].includes(b))return;champBot=b}bind(b);if(home)draw();else navTo(m,1,m?r:0)}
function edit(b,j){bind(b<0?selected:b);navTo(m,b<0?0:1,j)}
function titleBox(b,j){return '<input class="teamName" aria-label="队伍名称" maxlength="32" title="队伍名称" value="'+esc(names[m][b+1][j])+'" onchange="rename('+b+','+j+',this)">'}
function rename(b,j,el){let a=j<0?botNames:names[m][b+1],i=j<0?b:j
 if(!el.value.trim()){el.value=a[i];say('名称不能为空');return}
 snapshot();a[i]=el.value.trim();el.value=a[i];$('back').disabled=false
 if(home){if(j<0)document.querySelectorAll('[data-title="'+b+'"]').forEach(x=>x.textContent=a[i]);if(b===selected&&j===round)document.querySelectorAll('.enemyLabel').forEach(x=>x.textContent=a[i])}
 else if(j<0)draw()
}
function roundButton(i,on){
 return '<button class="roundKey '+(on?'on':'')+'" draggable="true" ondragstart="dragRound='+i+';event.dataTransfer.setData(\'text/plain\',\'round\')" ondragend="dragRound=null" ondragover="event.preventDefault()" ondrop="reorder(event,'+i+')" onclick="selectRound('+i+')" title="拖动序号交换整队">'+(m?'队 ':'F')+(i+1)+'</button>'
}
function selectRound(i){if(home){if(m)round=i;else rookie=i;r=i;draw()}else navTo(m,s,i)}
function reorder(e,i){e.preventDefault();if(dragRound===null||dragRound===i)return
 let from=dragRound;dragRound=null;snapshot()
 let b=home?(def?3:-1):(s?active:-1)
 exchange(b<0?state[m][0]:pool[b][m],from,i);exchange(names[m][b+1],from,i)
 if(m&&s===1&&active<3&&m===1)enemyRounds[active]=i;else if(m)round=i;else if(!s)rookie=i;r=i;draw();say('第 '+(from+1)+' 队 ⇄ 第 '+(i+1)+' 队，队名和练度已随队移动')}
function chromeBar(){
 sync();document.body.classList.toggle('home',home)
 $('modes').innerHTML=modesList.map((v,i)=>btn(v,'toLobby('+i+')',i===m)).join('')
 roleHeader();if(home){if(m===2)champion();else{renderLobby();quickBar();enableDrag($('lobby'),def,false);homeRoles()}homeShortcuts();return}
 $('crumb').innerHTML=btn('‹　对战预览','toLobby(m)')+'<b>编队</b>　'+(s?'编辑对象':'对战对象')+'<select aria-label="对战对象" onchange="pick(+this.value)">'+botNames.slice(0,m===2?3:4).map((t,i)=>'<option value="'+i+'" '+(active===i?'selected':'')+'>'+(i<3?'BOT 0'+(i+1)+' · ':'')+esc(t)+'</option>').join('')+'</select>队伍名称 '+titleBox(s?active:-1,r)+btn('存为队伍预设','saveSquad()')+btn('完整练度','openLab(s?active:-1,r,p)')
}
function tiny(t){return t.map(u=>u?'<img src="'+unitImage(u.k)+'" alt="'+esc(D[u.k].name)+'">':'<span>＋</span>').join('')}
function renderLobby(){
 let b=def?3:-1,j=m?round:def?0:rookie,own=def?pool[3][m]:state[m][0],opp=pool[selected][m],z=m?enemyRounds[selected]:0
 let ownType=def?(m===1?12:3):(m===0?4:m===1?13:19)
 let ownNum=j+1
 let ownPower=m===2?finalPower(0,ownNum):savedPower(ownType,ownNum)
 let oppPower=m===2?finalPower(1,z+1):botPower(m===1?1:0,selected,z+1)
 let cards=(t,id,n)=>'<div class="preview">'+t.map((u,i)=>card(u,'edit('+[id,n]+');navTo(m,s,r,'+i+')')).join('')+'</div>'
 $('lobby').innerHTML='<section class="arena"><div class="arenaTitle"><strong>'+['ROOKIE','SPECIAL','CHAMPION'][m]+' ARENA</strong><div>对战预览　/　'+modesList[m]+'</div></div><div class="match"><article><div class="row"><b>我方</b>'+btn('主阵容','def=false;draw()',!def)+btn('防守库','def=true;draw()',def)+'<div class="end"></div>'+own.map((_,i)=>roundButton(i,j===i)).join('')+'</div>'+cards(own[j],b,j)+'<div class="row">'+titleBox(b,j)+teamPowerTag(ownPower)+btn('编队　›','edit('+[b,j]+')',true)+'</div></article><div class="vsMark">VS<small>'+(!m?'1 vs 1':round===z?'ROUND 0'+(z+1):'队 '+(round+1)+' / 队 '+(z+1))+'</small></div><article><div class="row"><small>BOT 0'+(selected+1)+'</small><b data-title="'+selected+'">'+esc(botNames[selected])+'</b><div class="end"></div>'+opp.map((_,i)=>enemyButton(i,z)).join('')+'</div>'+cards(opp[z],selected,z)+'<div class="row"><b class="enemyLabel">'+esc(names[m][selected+1][z])+'</b>'+teamPowerTag(oppPower)+btn('编队　›','edit('+[selected,z]+')',true)+'</div></article></div></section><section class="opponents"><div class="row"><h2>对手列表　<small>03 / 03</small></h2><span>直接修改 Bot 和队伍名称　·　点击队伍预览对位</span><div class="end"></div><button onclick="undo()" '+(historyStack.length?'':'disabled')+'>↶ 撤销</button>'+btn('保存草稿','saveAll()',true)+'</div>'+pool.slice(0,3).map((v,i)=>'<article class="rival '+(i===selected?'focus':'')+'"><button class="identity" onclick="pick('+i+')">BOT<b>0'+(i+1)+'</b></button><div class="nickname"><small>对手名称</small><input aria-label="Bot '+(i+1)+' 名称" maxlength="20" value="'+esc(botNames[i])+'" onchange="rename('+i+',-1,this)"></div><div class="miniGroups">'+v[m].map((t,k)=>'<div class="mini"><button class="'+(i===selected&&k===z?'picked':'')+'" onclick="enemyRounds['+i+']='+k+';pick('+i+')"><small>0'+(k+1)+'</small>'+tiny(t)+'</button><div class="miniInfo">'+t.map(u=>u?'<span>'+esc(D[u.k].name)+'</span>':'<span>空</span>').join('')+'</div><div class="miniPower">'+teamPowerTag(botPower(m===1?1:0,i,k+1))+'</div>'+titleBox(i,k)+'</div>').join('')+'</div><div class="actions">'+btn('预览对战','pick('+i+');versus()',selected===i)+btn('编辑阵容','edit('+[i,m?enemyRounds[i]:0]+')')+'</div></article>').join('')+'</section>'
}
draw()
