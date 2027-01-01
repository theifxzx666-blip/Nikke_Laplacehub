// Workbench-only transport. Browser save/undo never writes the server database.
if(window.chrome?.webview){
 const port=window.chrome.webview
 const toolbar=$('hubTools')
 toolbar.insertAdjacentHTML('afterbegin',btn('存档同步','syncArena()',true))
 let roster=null,blocked=[],account="",finalAutoSettle=false,publishedId=null
 function target(){
  let defense=home?def:s===1&&active===3
  let type=defense?[3,12][m]:[4,13,19][m]
  let index=home?(m?round:defense?0:rookie):r
  return {type,index,row:(defense?pool[3][m]:state[m][0])[index]}
 }
 window.syncArena=()=>{
  let {type,index,row}=target(),ok=roster&&(home||!s||active===3)&&row?.some(Boolean)&&!blocked.includes(type+'-'+(index+1))
  const locked=m===2&&currentFinal(), matching=locked&&publishedId&&publishedId===finalRecord.lockId
  modal('存档同步','<div class="row"><b>'+esc(account||'正在读取当前账号')+'</b><div class="end"></div>'+btn('一键发放缺失角色','grantArena()',true)+'</div><p>向当前账号补发缺失角色，发放前需确认。保存草稿不会修改游戏。</p>'+
   '<h3>我方 · '+modesList[m]+' / '+([3,12].includes(type)?'防守':'进攻')+' / 第 '+(index+1)+' 队</h3>'+
   '<div class="preset row">'+tiny(row||[])+'<div class="end"></div>'+btn('重新读取存档','readArena()')+(ok?btn('写入此队','writeArena()',true):'')+'</div>'+
   '<p>重新读取会替换草稿中已存档的队伍。写入仅更新当前五个站位，不改角色养成。'+(blocked.length?'有 '+blocked.length+' 支队包含无法映射的角色，已保留。':'')+'</p>'+
   '<h3>独立对手配置</h3><p>三个 Bot 各一支新人队和三支特殊队。仅同步名称、站位、等级与技能，其余练度继承当前存档。需安装配套服务端补丁。</p>'+
   (roster?btn('更新三个 Bot','writeBots()',true):'请先读取存档')+btn('停用 Bot','disableArenaBots()')+'<h3>第 01 组 · 冠军决赛</h3><p>仅交接锁定阵容和读取配套战报。关闭本地开关后，已发布配置需单独停用。</p>'+
   (locked?btn(matching?'重新发布':'发布锁阵','publishFinal()',true):'先在冠军页锁定双方队伍。')+
   (matching?btn('读取战报','pullFinal()')+btn('立即结算','settleFinalNow()',true)+btn('重置到开战前','resetFinal()'):'')+
   (publishedId?'<div class="row"><label><input type="checkbox" '+(finalAutoSettle?'checked':'')+' onchange="setFinalAuto(this.checked)"> 自动结算</label>'+btn('停用已发布决赛','clearFinal()')+'</div>':'<p>暂无已发布的决赛配置。</p>')+'<p id="syncNotice"></p>')
 }
 window.publishFinal=()=>{
  if(m!==2||!currentFinal())return
  port.postMessage({op:'final',lockId:finalRecord.lockId,sides:finalRecord.data.sides,ownerRed:ownRole()==='进攻'})
 }
 window.pullFinal=()=>port.postMessage({op:'report',lockId:finalRecord.lockId})
 window.setFinalAuto=enabled=>{port.postMessage({op:'finalAuto',enabled,lockId:publishedId})}
 window.settleFinalNow=()=>port.postMessage({op:'finalNow',lockId:finalRecord?.lockId})
 window.resetFinal=()=>port.postMessage({op:'finalReset',lockId:publishedId})
 window.clearFinal=()=>port.postMessage({op:'clearFinal',lockId:publishedId})
 window.grantArena=()=>port.postMessage({op:'grant'})
 window.readArena=()=>port.postMessage({op:'read'})
 window.disableArenaBots=()=>port.postMessage({op:'disable'})
 window.writeArena=()=>{
  let {type,index,row}=target()
  if(!roster||!row?.some(Boolean)||row.some(u=>u&&!roster.has(u.k))||blocked.includes(type+'-'+(index+1))){
   const warning='请先读取存档，确保队伍非空且成员均已拥有'
   if($('syncNotice')&&pop.open)$('syncNotice').textContent=warning;else say(warning)
   return
  }
  port.postMessage({op:'team',type,number:index+1,row:row.map(u=>u?.k??null)})
 }
 window.writeBots=()=>{
  let bots=pool.slice(0,3).map((v,i)=>({name:botNames[i],teams:[v[0][0],...v[1]]}))
  if(bots.some(b=>b.teams.some(t=>!completeTeam(t)||t.some(u=>!roster.has(u.k))))){$('syncNotice').textContent='请确保三个 Bot 均满编且角色已入库';return}
  port.postMessage({op:'bots',bots})
 }
 port.addEventListener('message',({data})=>{
  if(data.finalConfigured!==undefined)publishedId=data.finalConfigured?data.finalLockId:null
  if(data.finalAutoSettle!==undefined)finalAutoSettle=data.finalAutoSettle
  if((data.finalConfigured!==undefined||data.finalAutoSettle!==undefined)&&pop.open&&$('syncNotice'))syncArena()
  if(data.resetFinal&&finalRecord){finalRecord={...finalRecord,rounds:[],matchId:null,participants:null};try{persist()}catch{};draw()}
  if(data.message){if(pop.open&&$('syncNotice'))$('syncNotice').textContent=data.message;else say(data.message);return}
  if(data.results){
   if(m===2&&currentFinal()&&data.results.length&&data.results.every(r=>receiveFinalRound(data.lockId,data.lockId,data.players,r)))finalView()
   else if(pop.open&&$('syncNotice'))$('syncNotice').textContent='没有有效的连续回执或与当前锁阵冲突'
   return
  }
  if(!data.payload)return
  const {op,payload,number,type,row}=data
  account=data.nickname+' · '+data.account
  data=payload
  publishedId=data.finalConfigured?data.finalLockId:null
  finalAutoSettle=!!publishedId&&data.finalAutoSettle!==false
  teamPowerData=data.power||{}
  roster=new Map(data.characters.map(u=>[u.k,u]))
  ownedUnits=roster
  if(op==='initial'||op==='grant')onlyOwned=true
  if(op==='initial'&&available.length===191&&available.every(k=>!/^c[0-9]+$/.test(k)))available=keys.slice()
  blocked=[]
  if(op==='read')snapshot()
  syncLevel=data.level
  let n=0
  for(let {type,number,row,valid} of data.teams){
   let list=({3:pool[3][0],4:state[0][0],12:pool[3][1],13:state[1][0],19:state[2][0]})[type]
   if(!valid||!list?.[number-1]){blocked.push(type+'-'+number);continue}
   if(op==='grant'||op==='team')continue
   list[number-1]=row.map(k=>k?copy(roster.get(k)):null)
   n++
  }
  draw()
  if(op==='team'){
   let saved=data.teams.find(t=>t.type===type&&t.number===number)
   const ok=saved?.valid&&JSON.stringify(saved.row)===JSON.stringify(row)
   if(ok){if(pop.open)pop.close();if(!home)toLobby(m);say('游戏存档已回读一致 · 已重载，请重新登录游戏')}
   else say('存档回读不一致，请重新同步核对')
   return
  }
  if(op==='initial'&&!$('syncNotice'))return
  if(!pop.open||!$('syncNotice')){say('角色池已更新 · '+roster.size+' 人');return}
  syncArena()
  if(op==='grant'){$('syncNotice').textContent='发放指令执行完成，回读已拥有 '+roster.size+' 名角色。请重新登录游戏。';return}
  $('syncNotice').textContent='已读取 '+n+' 队 · '+roster.size+' 名可映射角色。未存档的队伍保留草稿。'
 })
 port.postMessage({op:'initial'})
}
