const initialTraining=()=>[{name:'满级技能 · 400',lv:400,s:[10,10,10],growth:[3,7,30]},{name:'基础测试 · 200',lv:200,s:[4,4,4],growth:[0,0,10]}]
let training=initialTraining(),loadIndex=0
const growth=u=>actualGrowth(u)
function detail(){
 const u=peek||team()[p],el=$('detail')
 if(!u){el.innerHTML='<div class="panel"><h2>P'+(p+1)+'　等待编入</h2>点击角色或拖动卡片到此站位。</div>';return}
 let x=D[u.k],fields=['突破','核心','好感度'],disabled=peek?'disabled':''
 loadIndex=Math.min(Math.max(loadIndex,0),Math.max(0,training.length-1))
 const select=(v,max,fn,min=0)=>'<select '+disabled+' onchange="'+fn+'">'+Array.from({length:max-min+1},(_,i)=>'<option '+(i+min===v?'selected':'')+'>'+ (i+min)+'</option>').join('')+'</select>'
 el.innerHTML='<div class="profile"><button onclick="showArt(\''+u.k+'\')"><img src="'+unitImage(u.k)+'"></button><div><small>'+(peek?'角色预览':'P'+(p+1)+'　/　练度配置')+'</small><h3>'+x.name+'</h3>'+x.element+' · '+x.role+' · '+x.weapon+' · 爆裂 '+rom[x.burst]+'</div></div><div class="panel settings">'+(peek?btn('编入队伍',"choose('"+u.k+"')",true)+btn('返回','peek=null;detail()'):'<div class="row">'+btn('完整练度 / 装备','openLab(s?active:-1,r,p)',true)+btn('快速存队','saveSquad()')+'</div><div class="row"><b>练度预设</b>'+btn('管理 / 新建','trainingModal()')+'</div><div class="row"><select id="trainingList" onchange="loadIndex=+this.value">'+training.map((v,i)=>'<option value="'+i+'" '+(i===loadIndex?'selected':'')+'>'+esc(v.name)+'</option>').join('')+'</select><button class="on" onclick="applyTraining()" '+(!training.length?'disabled':'')+'>导入</button></div>')+'<div class="row"><b>'+(u.manual?'指定等级':'同步等级')+'</b><input min="1" max="1400" type="number" required '+disabled+' value="'+u.lv+'" onchange="level(this,-1)">'+(peek?'':btn('←','swap(p,p-1)')+btn('→','swap(p,p+1)')+btn('移出','removeUnit()'))+'</div><div class="growth">'+fields.map((v,i)=>'<label>'+v+(i===2&&!bondMax(u,3)?'<small>不适用</small>':select(growth(u)[i],[starMax(u),growth(u)[0]===3?7:0,bondMax(u,growth(u)[0])][i],'setGrowth('+i+',+this.value)',i===2?1:0))+'</label>').join('')+'</div><small>'+classification(u.k)+' · 好感上限 '+bondMax(u,growth(u)[0])+'　'+(u.manual&&!peek?btn('恢复同步','followLevel()'):'')+'</small>'+x.skills.map(([n,desc],i)=>'<div class="skill"><div class="row"><b>'+['技能 1','技能 2','爆裂'][i]+'　'+esc(n||'未收录')+'</b>'+select(u.s[i],10,'level(this,'+i+')',1)+'</div><details><summary>技能说明</summary><p>'+esc(desc[u.s[i]-1]||'暂无对应中文说明')+'</p></details></div>').join('')+'</div>'
}
function setGrowth(i,v){let current=team()[p];if(catalog.fav[fields(current).fav]?.[2]&&((i===2&&v<30)||(i===0&&v<2))){say('请先卸下专属品');detail();return}snapshot();let u=team()[p];u.growth=copy(growth(u));u.growth[i]=v;if(i===2)u.manualBond=true;u.growth=growth(u);draw()}
function applyTraining(){let u=team()[p],v=training[loadIndex];if(!u||!v)return;if(catalog.fav[fields(u).fav]?.[2]&&actualGrowth({...u,growth:v.growth,manualBond:v.manualBond})[2]<30){say('请先卸下专属品');return}snapshot();Object.assign(u,{lv:v.manual===false?syncLevel:v.lv,manual:v.manual!==false,manualBond:v.manualBond??false,s:copy(v.s),growth:copy(v.growth)});draw();say('已导入 '+v.name+' · 仅当前角色')}
function trainingModal(){
 let u=team()[p]
 modal('练度预设','<p>等级、突破、核心、好感度和三项技能一起保存。导入时保留角色与站位。</p>'+(u&&!peek?'<div class="row"><input id="trainName" maxlength="30" placeholder="为当前练度命名">'+btn('存为新预设','addTraining()',true)+'</div>':'')+'<p id="trainError"></p>'+training.map((v,i)=>'<div class="preset row"><b>'+esc(v.name)+'</b> Lv.'+v.lv+'　技能 '+v.s.join('/')+'　突破 / 核心 / 好感 '+v.growth.join('/')+'<div class="end"></div>'+(u&&!peek?btn('导入','loadIndex='+i+';pop.close();applyTraining()'):'')+btn('删除','snapshot();training.splice('+i+',1);draw();trainingModal()')+'</div>').join('')+'<small>使用底栏保存，可在下次打开时继续使用。</small>')
}
function addTraining(){let name=$('trainName').value.trim(),u=team()[p];if(!name||training.some(x=>x.name===name)){$('trainError').textContent='请输入未使用的预设名称';return}snapshot();training.push({name,manual:!!u.manual,manualBond:!!u.manualBond,lv:u.lv,s:copy(u.s),growth:copy(growth(u))});loadIndex=training.length-1;draw();trainingModal()}
function quickBar(){
 $('lobby').querySelector('.arenaTitle').insertAdjacentHTML('beforeend','<div class="quick left">'+btn('队伍预设',def?'edit(3,m?round:0);presets()':'presets()')+btn('我方练度','openLab(def?3:-1,m?round:def?0:rookie,-1)')+btn('BOT 练度','openLab(selected,m===1?enemyRounds[selected]:0,-1)')+'</div><div class="quick right">'+(def?btn('查看进攻','def=false;draw()'):btn('整组镜像','groupCopy(m?0:rookie)'))+'</div>')
}
function versus(){
 let defending=home&&def,n=m||defending?0:rookie
 modal(modesList[m]+'　/　'+esc(botNames[active]),'<div class="row"><b>'+(defending?'我方防守库':ownRole())+'</b><div class="end"></div>'+btn(flip?'右侧反向':'编队视角 · 同向','flip=!flip;versus()',flip)+(defending?'':btn('复制到右侧 →','groupCopy('+n+')')+(m===2?btn('互换攻守','reverseSides('+n+')'):''))+'<div class="end"></div><b>'+enemyRole()+'</b></div>'+pairs(defending,flip)+'<small>拖动同侧角色交换位置，拖左侧序号交换整队。右侧 '+(flip?'P5 → P1':'P1 → P5')+'，变更直接同步到编队。</small><div class="row">'+btn('撤销','undo();versus()')+btn('保存并关闭','if(saveAll())pop.close()',true)+'</div>')
 enableDrag($('pop'),defending,flip)
}
function pairs(defending,rev){
 let n=m||defending?0:rookie,a=defending?pool[3][m]:state[m][0]
 let ownType=defending?(m===1?12:3):(m===0?4:m===1?13:19)
 return state[m][1].map((t,i)=>'<div class="duel '+(m?'compact':'')+'">'+[a[i+n],t].map((v,y)=>'<div class="squad"><button class="grip" draggable="true" title="拖动交换整队">⠿<br>0'+(i+1)+'</button><div class="squadTitle">'+esc(names[m][y?active+1:defending?4:0][y?i:i+n])+teamPowerTag(m===2?(y?finalPower(1,i+1):finalPower(0,i+n+1)):(y?botPower(m===1?1:0,active,i+1):savedPower(ownType,i+n+1)))+'</div><div class="row">'+(y&&rev?[...v].reverse():v).map((u,j)=>card(u,"if(pop.open)pop.close();"+(defending&&!y?'bind(3);':'')+'navTo('+[m,defending?1:y,y?i:i+n,y&&rev?4-j:j]+')')).join('')+'</div></div>').join('<b>VS<small>0'+(i+1)+'</small></b>')+'</div>').join('')
}
function enableDrag(root,defending,rev){
 let source
 root.querySelectorAll('.squad,.preview').forEach((node,index)=>{
  let y=index%2,i=node.matches('.preview')?(m?(y?enemyRounds[selected]:round):y||defending?0:rookie):Math.floor(index/2)+(!m&&!y&&!defending?rookie:0)
  let side=y?active+1:defending?4:0
  function hook(el,j){
   el.draggable=true
   el.ondragstart=e=>{source={side,i,j};e.dataTransfer.setData('text/plain','arena');e.stopPropagation()}
   el.ondragover=e=>{if(source&&source.side===side&&(j<0)===(source.j<0)){e.preventDefault();el.classList.add('over')}}
   el.ondragleave=()=>el.classList.remove('over')
   el.ondrop=e=>{
    e.preventDefault();el.classList.remove('over')
    if(!source||source.side!==side||(j<0)!==(source.j<0))return
    let ts=side?pool[side-1][m]:state[m][0],k=source.i,q=source.j
    if(i===k&&j===q)return
    snapshot()
    if(j<0){exchange(ts,i,k);exchange(names[m][side],i,k)}
    else [ts[i][j],ts[k][q]]=[ts[k][q],ts[i][j]]
    draw();if(root===$('pop'))versus();else say('已同步到实际编队')
   }
  }
  if(node.querySelector('.grip'))hook(node.querySelector('.grip'),-1)
  node.querySelectorAll('.card').forEach((el,j)=>hook(el,y&&rev?4-j:j))
 })
}
function readyPair(){
 if(useChampionFinal)return currentFinal()?finalView():reviewFinal()
 const missing=state[2].flatMap((ts,y)=>ts.flatMap((t,i)=>t.includes(null)?[(y?botNames[active]:'我方')+' 第 '+(i+1)+' 队']:[]))
 if(missing.length){say('尚未满编 · '+missing.join('、'));return}
 if(saveAll())modal('第 01 组　/　对阵已保存','<h3>我方 '+ownRole()+'　VS　'+enemyRole()+'　'+esc(botNames[active])+'</h3><p>双方各 5 队，按队号依次对位。当前仅保存本地配置，未向游戏发起战斗。</p>'+btn('查看对位','versus()',true))
}
function champion(){
 def=false
 $('lobby').innerHTML='<section class="champ"><div class="league"><div><small>CHAMPION ARENA　 /　 GROUP 01</small><h2>冠军竞技场　·　同组 1 对 1</h2></div>'+btn('我方练度','openLab(def?3:-1,m?round:def?0:rookie,-1)')+btn('BOT 练度','openLab(selected,0,-1)')+btn('队伍预设','presets()')+btn('互换攻守','reverseSides(0)')+btn('撤销','undo()')+btn('保存草稿','saveAll()')+btn(useChampionFinal?'总决赛':'确认对阵','readyPair()',true)+'</div>'+finalBar()+'<div class="challengers"><b>我方　/　'+ownRole()+'</b><strong>VS</strong><select aria-label="同组对手" onchange="pick(+this.value)">'+botNames.slice(0,3).map((v,i)=>'<option value="'+i+'" '+(selected===i?'selected':'')+'>' +enemyRole()+' · BOT 0'+(i+1)+'　'+esc(v)+'</option>').join('')+'</select></div><div class="leagueNote">当前仅匹配所选对手　·　点击角色进入编队　·　拖角色换位，拖左侧序号换序</div>'+pairs(false,false)+'</section>'
 enableDrag($('lobby'),false,false)
}

