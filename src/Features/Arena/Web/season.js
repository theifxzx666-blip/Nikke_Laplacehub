// 本地测试参数，不覆盖游戏静态表
const ruleFields=[
 ['赛季与入场',['hours','赛季时长 · 小时',1,8760,24],['reset','每日刷新 · UTC 时',0,23,0],['rook','新人每日次数',0,99,3],['special','特殊每日次数',0,99,2],['wait','对战冷却 · 秒',0,3600,0],['gate','上季积分榜前 N · 0 不限',0,10000,0]],
 ['奖励预览 · 测试点',['cut1','一档截止名次',1,9999,1],['cut2','二档截止名次',2,10000,4],['gold','一档季奖',0,100000,300],['silver','二档季奖',0,100000,150],['rest','其余季奖',0,100000,50],['daily','每日参与奖',0,100000,10]]
]
const ruleNums=ruleFields.flatMap(x=>x.slice(1))
function testDefaults(){return {enabled:false,start:new Date().toISOString().slice(0,16),...Object.fromEntries(ruleNums.map(([k,l,a,b,v])=>[k,v]))}}
let seasonRules=testDefaults()
function rulesPage(x=seasonRules){
 const fields=items=>items.map(([k,l,a,b])=>'<label>'+l+'<input type="number" name="'+k+'" required min="'+a+'" max="'+b+'" value="'+x[k]+'"></label>').join('')
 const [entry,reward]=ruleFields
 modal('赛季与规则',`
 <div class="ruleModes row">
  ${btn('私服兼容','rulesPage({...readRules(),enabled:false})',!x.enabled)}
  ${btn('限时测试','rulesPage({...readRules(),enabled:true})',x.enabled)}
  <span>${x.enabled?'本地试算 · 不扣除门票，不发放奖励':'私服常开 · 显示 99 次，切换限时测试可编辑下方参数'}</span>
  <div class="end"></div>${btn('重置测试值','rulesPage({...testDefaults(),enabled:true})')}
 </div>
 <form id="ruleEdit" oninput="rulePreview()" onsubmit="return false">
 <input type="hidden" name="enabled" value="${Number(x.enabled)}">
 <fieldset ${x.enabled?'':'disabled'}>
  <section><h3><em>01</em>赛季与入场<small>UTC</small></h3>
   <div class="ruleGrid"><label style="grid-column:span 2">赛季起点<input name="start" type="datetime-local" value="${esc(x.start)}" required></label>
   ${fields(entry.slice(1,5))}</div>
   <div class="ruleGrid two">${fields(entry.slice(5))}</div>
  </section>
  <section><h3><em>02</em>奖励档位<small>测试点</small></h3>
   <div class="ruleGrid two">${fields(reward.slice(1,3))}</div>
   <div class="ruleGrid">${fields(reward.slice(3,6))}</div>
   <div class="ruleGrid two">${fields(reward.slice(6))}<span>完成至少一场对战<br>每日可领取一次</span></div>
  </section>
 </fieldset></form>
 <section class="ruleTrial"><h3><em>03</em>对战试算<small>${x.enabled?'实时预览':'未启用'}</small></h3>
 <div class="ruleSample"><fieldset class="ruleGrid" oninput="rulePreview()" ${x.enabled?'':'disabled'}>
 <label>当日已战<input type="number" id="played9" min="0" max="9999" value="0"></label>
 <label>距上场 · 秒<input type="number" id="gap9" min="0" value="3600"></label>
 <label>试算名次<input id="trialRank" type="number" min="1" max="10000" value="1"></label></fieldset>
 <div class="ruleOutput" aria-live="polite">${x.enabled?'':'当前沿用私服规则，测试参数暂不生效。'}<b id="limit9"></b><div id="trialResult"></div></div></div></section>
 <div class="row ruleFoot"><b id="ruleIssue"></b><div class="end"></div>${btn('取消','pop.close()')}${btn('应用到草稿','commitRules()',true)}</div>`)
 pop.className='seasonPanel'
 rulePreview()
}

function readRules(){
 let f=$('ruleEdit').elements
 return {enabled:f.enabled.value==='1',start:f.start.value,...Object.fromEntries(ruleNums.map(([k])=>[k,f[k].valueAsNumber]))}
}
function ruleError(x){
 for(let [k,l,a,b] of ruleNums)if(!Number.isInteger(x[k])||x[k]<a||x[k]>b)return l+' 需为 '+a+'–'+b+' 的整数'
 if(!/^\d{4}-\d\d-\d\dT\d\d:\d\d$/.test(x.start)||!Number.isFinite(Date.parse(x.start+'Z')))return '请填写有效 UTC 起点'
 if(x.cut1>=x.cut2)return '二档截止名次须大于一档'
 if(x.gold<x.silver||x.silver<x.rest)return '奖励不能随名次下降而增加'
 return ''
}
function ruleClock(x,now=Date.now()){
 let begin=Date.parse(x.start+'Z'),end=begin+x.hours*3600000,day=86400000
 return {status:now<begin?'未开始':now>=end?'已截止':'进行中',end,reset:Math.min(end,(Math.floor((now-x.reset*3600000)/day)+1)*day+x.reset*3600000)}
}
function rulePreview(){
 let x=readRules(),n=$('trialRank').valueAsNumber,e=ruleError(x)
 $('ruleIssue').classList.toggle('error',!!e)
 $('ruleIssue').textContent=e||(!x.enabled?'当前使用私服兼容模式':'')
 $('trialResult').textContent=''
 $('limit9').textContent=''
 if(e||!x.enabled)return
 let used=$('played9').valueAsNumber,gap=$('gap9').valueAsNumber
 $('limit9').textContent=[$('played9'),$('gap9')].some(f=>!f.value||!f.validity.valid)?'请输入有效非负整数':'新人余 '+Math.max(0,x.rook-used)+' · 特殊余 '+Math.max(0,x.special-used)+' · 冷却余 '+Math.max(0,x.wait-gap)+' 秒 · 参与奖 '+(used?x.daily:0)+' 点'
 let c=ruleClock(x),fmt=t=>new Date(t).toISOString().slice(0,16).replace('T',' ')
 $('ruleIssue').textContent=c.status+' · 截止 '+fmt(c.end)+' UTC'+(c.status==='进行中'&&c.reset<c.end?' · 刷新 '+fmt(c.reset):'')
 $('trialResult').textContent=!$('trialRank').validity.valid||!n?'请输入 1–10000 的名次':'季奖 '+(n<=x.cut1?x.gold:n<=x.cut2?x.silver:x.rest)+' 点 · '+(!x.gate||n<=x.gate?'符合模拟报名条件':'未达模拟报名线')+' · 每场冷却 '+x.wait+' 秒'
}
function commitRules(){
 let x=readRules()
 if(!x.enabled&&ruleError(x))x={...seasonRules,enabled:false}
 if(ruleError(x)){rulePreview();return}
 snapshot();seasonRules=x;pop.close();draw();say('规则已更新 · 保存草稿后保留')
}

let useChampionFinal=false,finalRecord=null
function finalCandidate(){
 let pair=copy(state[2]);normalizeAll(pair.flat())
 return {group:1,source:'同组手动指定 · 测试',season:seasonRules.enabled?[seasonRules.start,seasonRules.hours]:null,
  sides:[-1,active].map((id,i)=>({id,name:i?botNames[id]:'我方',role:i?enemyRole():ownRole(),teams:pair[i].map((t,j)=>({name:names[2][id+1][j],slots:t.map((u,k)=>({slot:k+1,unit:u}))}))}))}
}
function finalError(v){
 if(m!==2||active!==champBot||![0,1,2].includes(active))return '请重新选择同组对手'
 if(seasonRules.enabled&&ruleClock(seasonRules).status!=='进行中')return '当前不在测试赛季内'
 for(let side of v.sides){
  let units=side.teams.flatMap(t=>t.slots.map(x=>x.unit))
  if(side.teams.length!==5||side.teams.some(t=>t.slots.length!==5)||units.some(u=>!u||!D[u.k]))return side.name+' 需要五支完整队伍'
  if(new Set(units.map(u=>u.k)).size!==25)return side.name+' 存在跨队重复角色'
 }
 return ''
}
function currentFinal(){
 return useChampionFinal&&finalRecord&&Array.isArray(finalRecord.rounds)&&!finalError(finalRecord.data)&&JSON.stringify(finalRecord.data)===JSON.stringify(finalCandidate())
}
function finalBar(){
 let label=!useChampionFinal?'关闭 · 保留同组测试':currentFinal()?'总决赛已锁定':finalRecord?'请重新确认阵容 · 旧手填比分不计入战报':'手动指定两席 · 待确认'
 return '<div class="row" style="justify-content:center;padding:6px;background:#e5ebff;color:#333a77"><label style="cursor:pointer"><input type="checkbox" onchange="toggleFinal(this.checked)" '+(useChampionFinal?'checked':'')+'> <b>由冠军竞技场完成决赛</b></label>　'+label+(currentFinal()?btn('决赛详情','finalView()'):'')+'</div>'
}
function toggleFinal(on){snapshot();useChampionFinal=on;finalRecord=null;draw()}
function reviewFinal(){
 let data=finalCandidate(),error=finalError(data)
 const heading=side=>'<strong>'+esc(side.name)+'　·　'+side.role+'</strong>'
 const squad=t=>'<div class="finalSquad"><b title="'+esc(t.name)+'">'+esc(t.name)+'</b><div>'+tiny(t.slots.map(x=>x.unit))+'</div></div>'
 const [left,right]=data.sides
 modal('确认总决赛队伍','<p>第 01 组　/　手动指定决赛双方，各 5 队。两侧站位均从左到右排列（P1 → P5）。</p>'+
 '<div class="finalPairs">'+heading(left)+'<em>VS</em>'+heading(right)+
 left.teams.map((t,i)=>squad(t)+'<em>0'+(i+1)+'</em>'+squad(right.teams[i])).join('')+'</div>'+
 '<div class="row ruleFoot"><b class="error">'+esc(error||'仅替换本地决赛记录并保存工作区，不触发服务器战斗。')+'</b><div class="end"></div>'+btn('返回','pop.close()')+(error?'':btn('写入总决赛配置','lockFinal()',true))+'</div>')
 pop.className='seasonPanel finalReview'
 pop.scrollTop=0
}
function lockFinal(){
 let data=finalCandidate()
 if(!useChampionFinal||finalError(data))return
 snapshot();finalRecord={data,lockId:crypto.randomUUID(),rounds:[],lockedAt:new Date().toISOString()}
 if(!saveAll()){undo();return}
 draw();finalView()
}
function finalView(){
 if(!currentFinal())return
 const {data,rounds}=finalRecord
 const [left,right]=data.sides
 const score=data.sides.map(side=>rounds.filter(r=>r.winner===side.id).length)
 const winner=score.findIndex(n=>n>=3)
 const squad=t=>'<div class="finalSquad"><b title="'+esc(t.name)+'">'+esc(t.name)+'</b><div>'+tiny(t.slots.map(x=>x.unit))+'</div></div>'
 const title=side=>'<strong>'+esc(side.name)+'　·　'+side.role+'</strong>'
 modal('总决赛 · 客户端战报','<p>第 01 组　/　固定五场，先获三胜锁定冠军　·　已收到 '+rounds.length+' / 5 场战报</p>'+
 '<div class="finalPairs reports">'+title(left)+'<em>'+score.join(' : ')+'</em>'+title(right)+
 left.teams.map((t,i)=>{
  let result=rounds[i],label=result?(result.winner===left.id?'◀ 我方胜':'对手胜 ▶'):'待回传'
  return squad(t)+'<div class="reportRound"><small>ROUND 0'+(i+1)+'</small><b>'+label+'</b></div>'+squad(right.teams[i])
 }).join('')+'</div>'+
 '<div class="row ruleFoot"><b>'+(winner>=0?(rounds.length===5?'已结算 · 冠军 · ':'冠军已锁定 · ')+esc(data.sides[winner].name)+(rounds.length<5?'　仍需回传 '+(5-rounds.length)+' 场':''):rounds.length?'等待后续客户端战报':'尚未收到客户端战报 · 本地页面不会启动游戏或判定胜负')+'</b><div class="end"></div>'+btn('返回对阵','pop.close()',true)+'</div>')
 pop.className='seasonPanel finalReview'
 pop.scrollTop=0
}


// 原型内部适配边界。由宿主完成身份和场次校验，禁止直接将本地编号当作 USN。
function receiveFinalRound(lockId,matchId,participantUsns,roundResult){
 if(!currentFinal()||!lockId||lockId!==finalRecord.lockId||!matchId||!roundResult)return false
 const {Round,WinnerUsn,LoserUsn}=roundResult
 if(!Array.isArray(participantUsns)||participantUsns.length!==2||participantUsns.some(x=>typeof x!=='string'||!x)||participantUsns[0]===participantUsns[1])return false
 const index=participantUsns.indexOf(WinnerUsn)
 if(index<0||participantUsns[1-index]!==LoserUsn||!Number.isInteger(Round)||Round<1||Round>5)return false
 const {rounds,data}=finalRecord
 if(rounds.length&&(matchId!==finalRecord.matchId||participantUsns.some((v,i)=>v!==finalRecord.participants[i])))return false
 const winner=data.sides[index].id
 if(Round<=rounds.length)return rounds[Round-1].winner===winner
 if(Round!==rounds.length+1)return false
 const old=finalRecord
 finalRecord={...old,matchId,participants:[...participantUsns],rounds:[...rounds,{winner}]}
 try{persist()}catch{finalRecord=old;return false}
 if(pop.open&&pop.querySelector('.reports'))finalView()
 return true
}
