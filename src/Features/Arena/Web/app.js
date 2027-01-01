const $=id=>document.getElementById(id),modesList=['新人竞技场','特殊竞技场','冠军竞技场'],nums=[1,3,5],rom={1:'Ⅰ',2:'Ⅱ',3:'Ⅲ',p:'全'},copy=structuredClone,keys=Object.keys(D)
let teamPowerData={}
const fmtTeamPower=v=>v==null?'':Number(v).toLocaleString('en-US')
const teamPowerTag=v=>v==null?'':'<span class="teamPower" title="存档战力">战力 '+fmtTeamPower(v)+'</span>'
const savedPower=(type,num)=>teamPowerData['saved-'+type+'-'+num]
const botPower=(mode,bot,num)=>teamPowerData['bot-'+mode+'-'+bot+'-'+num]
const finalPower=(side,num)=>teamPowerData['final-'+side+'-'+num]
const seeds=['noah biscuit anis-sparkling-summer rapunzel jackal','noise scarlet centi emilia drake','blanc alice noir pepper sugar','bay cinderella rosanna maiden privaty','liter naga harran helm modernia'].map(x=>x.split(' '))
let ownedUnits=new Map(),onlyOwned=false
const unit=k=>ownedUnits.has(k)?copy(ownedUnits.get(k)):({k,lv:syncLevel,s:D[k].profile?.slice(1)??[10,10,10]})
const blank=()=>Array(5).fill(null)
let rookie=0,flip=false;let state=nums.map((n,m)=>[0,1].map(s=>Array.from({length:m===0&&!s?5:n},(_,r)=>seeds[(r+s)%5].map(unit)))),book=[],historyStack=[],m=0,s=0,r=0,p=2,filter='',peek=null,drag=null,timer
try{let old=JSON.parse(localStorage.getItem('arena191v1'));if(old){state=old.state;book=old.book;r=rookie=old.rookie||0}}catch{}
const team=()=>state[m][s][r],op=()=>state[m][1-s][m?r:s?rookie:0],tag=i=>i?enemyRole():ownRole(),esc=v=>String(v).replaceAll('&','&amp;').replaceAll('<','&lt;').replaceAll('>','&gt;').replaceAll('"','&quot;')
const btn=(t,fn,on=false)=>'<button class="'+(on?'on':'')+'" onclick="'+fn+'">'+t+'</button>'
function say(t){$('toast').textContent=t;clearTimeout(timer);timer=setTimeout(()=>$('toast').textContent='',2450)}
function navTo(mode,side=0,round=0,pos=0){if(mode===2){if(active===3)bind(champBot);else champBot=active}m=mode;s=side;r=round;if(!m&&!s)rookie=r;p=pos;peek=null;home=false;draw()}
function taken(k){return state[m][s].findIndex((t,i)=>(m||i===r)&&t.some(u=>u?.k===k))}
function card(u,action,source='',mark=''){
 if(!u)return '<button class="card empty" onclick="'+action+'">＋</button>'
 let x=D[u.k],img=f=>'<img src="'+unitImage(f)+'" alt="">'
 return '<button title="'+esc(x.name)+' · '+x.role+' · '+x.weapon+'" aria-label="'+esc(x.name)+'" class="card '+(mark?'used':'')+'" data-used="'+mark+'" onclick="'+action+'" '+(source?'draggable="true" ondragstart="startDrag(event,\''+source+'\')"':'')+'><img class="person" src="'+unitImage(u.k)+'" alt=""><img class="frame" src="img/large-card-frame-'+(x.rarity==='SSR'?'gold':'cyan')+'.webp" alt=""><span class="badges '+x.el+'">'+img('element-'+x.el)+img('burst-'+(x.burst==='p'?'all':x.burst))+img('weapon-'+x.weapon.toLowerCase())+'</span><i>'+rom[x.burst]+'</i><strong><em>Lv.'+u.lv+'</em>'+x.name+'</strong></button>'
}
function startDrag(e,x){drag=x;e.dataTransfer.setData('text/plain',x)}
document.addEventListener('dragend',()=>{drag=null;document.querySelectorAll('.over').forEach(x=>x.classList.remove('over'))})
function drop(e,j){e.preventDefault();if(!drag)return;let x=drag;drag=null;if(x.startsWith('#'))swap(+x.slice(1),j);else put(x,j)}
function swap(i,j){if(i===j||j<0||j>4)return;snapshot();let t=team();[t[i],t[j]]=[t[j],t[i]];p=j;peek=null;draw();say('P'+(i+1)+' ⇄ P'+(j+1)+'　站位已交换')}
function put(k,j=p){
 let i=taken(k);if(i!==-1&&i!==r){say('已编入第 '+(i+1)+' 队，请先移出');return}
 if(i===r){let a=team().findIndex(u=>u?.k===k);if(a!==j)swap(a,j);else navTo(m,s,r,a);return}
 snapshot();team()[j]=poolUnit(k,m,s?active:-1);peek=null;p=j;draw();say(D[k].name+'　已编入 P'+(j+1))
}
function choose(k){let a=team().findIndex(u=>u?.k===k);if(a!==-1)return navTo(m,s,r,a);let empty=team().findIndex(u=>!u);put(k,team()[p]&&empty>=0?empty:p)}
function clearTeam(){snapshot();state[m][s][r]=blank();p=0;peek=null;draw();say('已清空本队，可撤销')}
function shift(d){let a=state[m][s];if(!a[r+d])return;snapshot();exchange(labels(),r,r+d);[a[r],a[r+d]]=[a[r+d],a[r]];r+=d;if(!m&&!s)rookie=r;draw()}
function conflict(t,mode,side,n){if(!mode)return '';for(let [i,x] of state[mode][side].entries())if(i!==n)for(let u of t)if(u&&x.some(y=>y?.k===u.k))return D[u.k].name+' 已在第 '+(i+1)+' 队';return ''}
function mirror(){let why=conflict(team(),m,1-s,m?r:s?rookie:0);if(why)return say(why+'，请用总览复制整组');snapshot();labels(1-s)[m?r:s?rookie:0]=labels()[r];state[m][1-s][m?r:s?rookie:0]=copy(team());say('已复制至'+tag(1-s)+'方第 '+(m?r+1:s?rookie+1:1)+' 队，练度独立');draw()}
function chain(t){
 let members=t.filter(Boolean).map(u=>D[u.k]),stages=['1','2','3'].map(x=>members.find(y=>y.burst===x||y.burst==='p'))
 return '<span>编入 <b>'+members.length+' / 5</b></span><span>爆裂阶段</span>'+stages.map((x,i)=>'<b class="'+(x?'':'bad')+'">'+rom[i+1]+' '+(x?.name??'缺失')+'</b>').join(' → ')+'<span>火力 '+members.filter(x=>x.role==='火力型').length+'　防御 '+members.filter(x=>x.role==='防御型').length+'　辅助 '+members.filter(x=>x.role==='辅助型').length+'</span>'
}
function draw(){
 chromeBar();if(home)return;
 $('writeGame').hidden=!window.writeArena||!ownedUnits.size||!!s&&active!==3


 $('stage').innerHTML='<div class="tabs"><div class="row">'+[0,1].map(i=>btn(i?botNames[active].slice(0,8).replace(/[&<>]/g,''):'我方'+ownRole(),'navTo('+[m,i,m?r:i?0:rookie]+')',s===i)).join('')+'</div><b><small>'+['ROOKIE','SPECIAL','CHAMPION'][m]+'　/　</small>'+tag(s)+'编队</b><div class="row">'+(r?btn('←','shift(-1)'):'')+state[m][s].map((_,i)=>roundButton(i,r===i)).join('')+(r+1<state[m][s].length?btn('→','shift(1)'):'')+'</div></div><div class="lineup">'+team().map((u,i)=>'<div class="slot '+(i===p?'active':'')+'" ondragover="event.preventDefault();this.classList.add(\'over\')" ondragleave="this.classList.remove(\'over\')" ondrop="drop(event,'+i+')"><span draggable="true" ondragstart="startDrag(event,\'#'+i+'\')">P'+(i+1)+'</span>'+card(u,'navTo('+[m,s,r,i]+')','#'+i)+'</div>').join('')+'</div><div class="chain" title="按站位取各阶段首个可用角色，仅显示覆盖，未模拟冷却与再进入">'+chain(team())+btn('组合详情 ↗','analysisView()')+'<button class="resetTeam" onclick="clearTeam()">重置本队</button>'+'</div>'
 $('back').disabled=!historyStack.length;library();detail()
}
function library(){poolbarDraw();
 $('filters').innerHTML=['','1','2','3','p'].map(v=>btn(v?rom[v]:'全部',"filter='"+v+"';library()",filter===v)).join('')
 let q=$('search').value.trim().toLowerCase(),klist=[...new Set([...seeds.flat(),...keys])].filter(k=>{let x=D[k];return (!onlyOwned||ownedUnits.has(k))&&allowed(k)&&(!filter||x.burst===filter||x.burst==='p')&&(!$('weapon').value||x.weapon===$('weapon').value)&&(!$('element').value||x.element===$('element').value)&&(!free.classList.contains('on')||taken(k)<0)&&(x.name+x.en+k).toLowerCase().includes(q)})
 $('count').textContent=klist.length+' / '+(onlyOwned?ownedUnits.size:keys.length)
 $('roster').innerHTML=klist.map(k=>{let i=taken(k);return '<div oncontextmenu="event.preventDefault();peek=unit(\''+k+'\');detail()">'+card(unit(k),"choose('"+k+"')",k,i<0?'':i===r?'P'+(1+team().findIndex(u=>u?.k===k)):'队 '+(i+1))+'</div>'}).join('')||'<p style="grid-column:1/-1">没有匹配角色，请调整筛选。</p>'
}
function removeUnit(){snapshot();team()[p]=null;peek=null;draw()}
function level(el,i){if(!el.checkValidity()||!el.value){say('请输入有效等级');detail();return}snapshot();if(i===-1)Object.assign(team()[p],{lv:+el.value,manual:true});else team()[p].s[i]=+el.value;draw()}
function showArt(k){$('art').innerHTML='<img src="'+unitImage(k,true)+'">';$('art').showModal()}
function modal(title,html){$('pop').className='';$('pop').innerHTML='<div class="row"><h2>'+title+'</h2><button class="end" onclick="pop.close()">关闭　×</button></div>'+html;if(!pop.open)pop.showModal()}
function groupCopy(n){snapshot();names[m][active+1]=copy(m?labels(0):[labels(0)[n]]);state[m][1]=copy(m?state[m][0]:[state[m][0][n]]);draw();if(pop.open)versus()}
function analysisView(){
 const t=team(),units=t.filter(Boolean),countBy=key=>[...new Set(units.map(u=>D[u.k][key]))].map(v=>v+' × '+units.filter(u=>D[u.k][key]===v).length).join('　')
 modal('组合详情　/　'+tag(s)+' 第 '+(r+1)+' 队','<div class="chain">'+chain(t)+'</div><p>属性分布　'+countBy('element')+'</p><p>武器分布　'+countBy('weapon')+'</p><h3>爆裂候选　·　P1 → P5</h3>'+['1','2','3'].map(b=>'<div class="preset"><b>'+rom[b]+'　</b>'+(t.map((u,i)=>u&&[b,'p'].includes(D[u.k].burst)?'P'+(i+1)+' '+D[u.k].name+'（'+(D[u.k].skills[2][0]||'未收录')+' Lv.'+u.s[2]+'）':'').filter(Boolean).join('　→　')||'缺少此阶段角色')+'</div>').join('')+'<p>同阶段按站位从左到右列出。全阶段角色会在多个阶段出现，实际释放受冷却、再进入和技能条件影响。</p><p>这里只检查阵容覆盖，不推算充能时间、战力或胜负。</p>')
}


