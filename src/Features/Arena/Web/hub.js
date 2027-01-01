const parts=['头部','躯干','手臂','腿部'],classes={'火力型':1,'防御型':2,'辅助型':3},cats=catalog.cats
const pattern=list=>Array.from({length:4},()=>Array.from({length:3},(_,i)=>[list[i]||'',11]))
function defaultSets(){return [['4 蓄力速度','ChgSpd'],['4 攻击 · 4 暴击 · 4 爆伤','Atk','Crit','CritDmg'],['4 攻击 · 4 暴击 · 4 优越','Atk','Crit','EleDmg'],['4 攻击 · 4 蓄速 · 4 优越','Atk','ChgSpd','EleDmg']].map(([name,...v],i)=>({name:'方案 '+(i+1)+'　'+name,note:'四件装备 · 11 阶',rows:pattern(v)}))}
let roles={},sets=defaultSets(),lab,edited,teamDraft
const roleKey=()=>m+'-'+active,ownRole=()=>m===2&&roles[roleKey()]?'防守':'进攻',enemyRole=()=>m===2&&roles[roleKey()]?'进攻':'防守'
function reverseSides(){if(m!==2)return;snapshot();roles[roleKey()]=!roles[roleKey()];draw();if(pop.open)versus();else say('已互换攻守身份 · 保留双方阵容与练度')}
function homeRoles(){
 const a=document.querySelectorAll('.match article>.row:first-child')
 a[0].querySelector('b').textContent=def?'我方防守库':'我方 · '+ownRole()
 a[1].querySelector('small').textContent='BOT 0'+(selected+1)+' · '+enemyRole()
}
function roleHeader(){
 if(!$('hubTools'))document.querySelector('header').insertAdjacentHTML('beforeend','<div id="hubTools">'+btn('赛季与规则','rulesPage()')+btn('保存与回滚','versions()')+'</div>')
}
const storeKey='arena191v2',backupKey='arenaLocalHistory'
function persist(){
 let old=localStorage.getItem(storeKey),next=JSON.stringify(pack()),log=JSON.parse(localStorage.getItem(backupKey)||'[]')
 if(old&&old!==next){log.unshift({time:new Date().toLocaleString(),data:old});localStorage.setItem(backupKey,JSON.stringify(log.slice(0,4)))}
 localStorage.setItem(storeKey,next)
}
function versions(){
 let v=JSON.parse(localStorage.getItem(backupKey)||'[]')
 modal('保存与回滚','<p>本地浏览器 · 全部竞技场、Bot、攻守身份与预设。恢复会替换当前草稿，可撤销。</p>'+btn('保存当前全部配置','if(saveAll())versions()',true)+(localStorage.getItem(storeKey)?btn('恢复最近保存','rollback(-1)'):'')+'<h3>写入前快照</h3>'+v.map((x,i)=>'<div class="row preset">'+esc(x.time)+' 前的版本<div class="end"></div>'+btn('恢复到草稿','rollback('+i+')')+'</div>').join(''))
}
function rollback(i){let v=JSON.parse(i<0?localStorage.getItem(storeKey):JSON.parse(localStorage.getItem(backupKey))[i].data);snapshot();restore(v);pop.close();toLobby(m);say('已恢复至草稿，请核对后保存')}
function fields(u){let [star,core,bond]=growth(u);return {lv:u.lv,manual:!!u.manual,manualBond:!!u.manualBond,star,core,bond,s0:u.s[0],s1:u.s[1],s2:u.s[2],...catalog.defaults[u.k],...u.extra}}
const slots=(b)=>b<0?state[m][0]:pool[b][m]
const owner=b=>b<0?'我方':(b<3?'BOT 0'+(b+1)+' · ':'')+botNames[b]
const range=(a,b)=>Array.from({length:b-a+1},(_,i)=>i+a)
function options(pairs,val){return pairs.map(([k,v])=>'<option value="'+esc(k)+'" '+(String(k)===String(val)?'selected':'')+'>'+esc(v)+'</option>').join('')}
function openLab(b,j=0,pos=-1,preset=-1){
 let list=slots(b).flatMap((t,i)=>t.map((u,k)=>u?{u,i,k}:null).filter(Boolean)),selectedRows=list.filter(q=>q.i===j&&(pos<0||q.k===pos))
 lab={b,list,chosen:new Set(selectedRows.length?selectedRows:list.slice(0,1)),patch:{},tab:preset<0?0:1,group:-1,preset}
 renderLab()
}
const titles={manual:'指定等级',manualBond:'指定好感',lv:'指定等级',sync:'同步器等级',star:'突破星级',core:'核心',bond:'好感度',s0:'技能 1',s1:'技能 2',s2:'爆裂',cube:'魔方类型',cubeLv:'魔方等级',fav:'收藏品',favLv:'收藏品等级'}
function changed(key,v){if(key==='lv'||key==='bond')delete lab.patch[key==='lv'?'manual':'manualBond'];
 if(v==='')delete lab.patch[key];else lab.patch[key]=isNaN(+v)?v:+v
 if(key.startsWith('opt')||key.startsWith('tier'))lab.group=-1
}
function input(k,t,list,min=0,max=9999){
 let values=(lab.focus?[lab.focus]:[...lab.chosen]).map(q=>fields(q.u)[k]??''),base=values.every(x=>x===values[0])?values[0]:'',v=lab.patch[k]??'',hint=values.length&&base!==''?'原 · '+(list?.find(([x])=>x==base)?.[1]??showVal(k,base)):new Set(values).size>1?'多值 · 保留':'继承'
 titles[k]=k.startsWith('enh')?parts[+k.slice(-1)]+'强化':k.startsWith('tier')?parts[+k[4]]+' '+(+k[5]+1)+'行阶数':t
 if(k==='bond'&&lab.chosen.size&&[...lab.chosen].every(q=>stats[q.u.k][0]===1))return '<label>好感度<input disabled placeholder="R 不适用"></label>';return '<label class="'+(v!==''?'marked':'')+'">'+t+(list?'<select':'<input type="number" min="'+min+'" max="'+max+'" placeholder="'+hint+'" value="'+v+'"')+' data-key="'+k+'" onchange="changed(\''+k+'\',this.value);this.parentElement.classList.toggle(\'marked\',this.value!==\'\')">'+(list?options([['',hint],...list],v)+'</select>':'')+'</label>'
}
function basics(){
 let fav=Object.entries(catalog.fav).filter(([k,v])=>v[2]&&[...lab.chosen].every(q=>D[q.u.k].code===v[2])).map(([k,v])=>[k,v[0]])
 return fastOptions()+'<h4>等级与成长</h4><div class="formGrid">'+[['lv',1,1400],['star',0,3],['core',0,7],['bond',1,40]].map(([k,a,b])=>input(k,titles[k],null,a,b)).join('')+'</div><h4>技能等级　'+btn('三项全 10','Object.assign(lab.patch,{s0:10,s1:10,s2:10});renderLab()')+'</h4><div class="formGrid">'+['s0','s1','s2'].map(k=>input(k,titles[k],null,1,10)).join('')+'</div><h4>魔方与收藏品</h4><div class="formGrid two">'+input('cube','魔方类型',[[0,'卸下'],...Object.entries(catalog.cubes).map(([k,v])=>[k,v[0]])])+input('cubeLv','魔方等级',null,1,15)+input('fav','收藏品',[[0,'卸下'],['R','R · 按武器匹配'],['SR','SR · 按武器匹配'],...fav])+input('favLv','收藏品等级',null,0,15)+'</div><p>指定等级优先，1 级有效。好感度默认跟随当前突破上限。</p>'
}
function gearForm(){
 for(let i=0;i<4;i++){titles['enh'+i]=parts[i]+'强化'}
 return parts.map((name,i)=>'<section class="gear"><div class="formGrid two">'+input('gear'+i,name,[[0,'卸下'],...range(1,10).map(n=>['T'+n,'T'+n+' · 按职业'])])+input('enh'+i,'强化',null,0,5)+'</div>'+range(0,2).map(j=>'<div class="formGrid two">'+input('opt'+i+j,name+' · 词条 '+(j+1),[['none','清空'],...Object.entries(cats).map(([k,v])=>[k,v[0]])])+input('tier'+i+j,'阶数',null,1,15)+'</div>').join('')+'</section>').join('')
}
function equipAll(){for(let i=0;i<4;i++){titles['gear'+i]=parts[i];titles['enh'+i]=parts[i]+'强化';lab.patch['gear'+i]='T10';lab.patch['enh'+i]=5}renderLab();$('issue').textContent='已选 T10 +5，预览后应用'}
function summarySet(x){let a={};x.rows.flat().forEach(([k,n])=>{if(k){let t=cats[k][0]+' '+n+'阶';a[t]=(a[t]||0)+1}});return Object.entries(a).map(([k,n])=>k+' × '+n).join('　')}
function editSet(i){
 edited=i<0?{name:'',note:'',rows:pattern([])}:copy(sets[i])
 modal('词条组 · '+(i<0?'新增':'编辑'),'<div class="row"><input id="sn" placeholder="名称" maxlength="36" value="'+esc(edited.name)+'"><input id="memo" class="wide" placeholder="备注" maxlength="100" value="'+esc(edited.note)+'">'+btn('首件同步四件','syncSet()')+'</div><p>每格为类型及阶数。空格在应用时清除该行。</p><div id="matrix"></div><p id="issue"></p>'+btn('返回','backToPresets()')+btn('保存预设组','keepSet('+i+')',true));matrix()
}
function matrix(){if(issue)issue.textContent='';$('matrix').innerHTML=edited.rows.map((row,a)=>'<div class="row scheme"><b>'+parts[a]+'</b>'+row.map(([k,n],b)=>'<div><select onchange="edited.rows['+a+']['+b+'][0]=this.value;matrix()">'+options([['','空行'],...Object.entries(cats).map(([v,x])=>[v,x[0]])],k)+'</select><select onchange="edited.rows['+a+']['+b+'][1]=+this.value;matrix()">'+options(range(1,15).map(i=>[i,i+' 阶']),n)+'</select><small>'+(k?' +'+cats[k][1][n-1]+'%':'')+'</small></div>').join('')+'</div>').join('')}
function syncSet(){edited.rows=parts.map(()=>copy(edited.rows[0]));matrix()}
function keepSet(i){
 edited.name=$('sn').value.trim();edited.note=$('memo').value.trim()
 if(!edited.name||!summarySet(edited)||edited.rows.some(row=>{let a=row.map(v=>v[0]).filter(Boolean);return new Set(a).size!==a.length})){$('issue').textContent='需填写名称和词条，同件类型不能重复';return}
 snapshot();if(i<0)sets.push(edited);else sets[i]=edited;draw();backToPresets()
}
function chooseRows(i){lab.groupMode=false;lab.chosen=new Set(lab.list.filter(q=>i===-1||q.i===i));renderLab()}
function renderLab(){
 const a=lab
 modal('练度编辑　/　'+esc(owner(a.b))+'　·　'+modesList[m],'<div class="lab"><div class="targets"><div class="targetTools"><div class="row">'+btn('全选','chooseRows(-1)')+btn('清空','chooseRows(-2)')+'<b>'+a.chosen.size+' / '+a.list.length+'</b></div>'+groupSelectors()+'</div>'+slots(a.b).map((t,i)=>'<div class="row">'+btn('选此队','chooseRows('+i+')')+'<b>0'+(i+1)+' '+esc(names[m][a.b+1][i])+'</b></div>'+a.list.filter(q=>q.i===i).map(q=>'<label><input type="checkbox" '+(a.chosen.has(q)?'checked':'')+' onchange="lab.chosen[this.checked?\'add\':\'delete\'](lab.list['+a.list.indexOf(q)+']);renderLab()"><img src="'+unitImage(q.u.k)+'"> P'+(q.k+1)+'　'+D[q.u.k].name+'<small>'+(growth(q.u)[2]?growth(q.u)[2]+'♥':'—')+'</small></label>').join('')).join('')+'</div><div><div class="row navLab">'+['基础练度','装备明细'].map((t,i)=>btn(t,'lab.tab='+i+';renderLab()',a.tab===i)).join('')+'</div><form id="patchForm" onsubmit="return false">'+[basics,equipment][a.tab]()+'</form></div></div><div class="row controls"><span id="issue">仅修改已选角色 · 清空输入即继承</span><div class="end"></div>'+btn('重置修改','lab.patch={};lab.group=-1;lab.auto=false;lab.list.forEach(q=>q.gear={});renderLab()')+btn('预览变更','previewLab()',true)+'</div>')
 pop.className='bigLab';let first=pop.querySelector('.targets input:checked');if(first){let list=pop.querySelector('.targets');list.scrollTop=Math.max(0,first.offsetTop-list.querySelector('.targetTools').offsetHeight-60)}
}

function resolvePatch(u){
 let old=fields(u),v={...old,...lab.patch},has=k=>Object.hasOwn(lab.patch,k)
 const check=(k,min,max)=>{if(has(k)&&(!Number.isInteger(v[k])||v[k]<min||v[k]>max))throw Error((titles[k]||k)+' 应为 '+min+' 至 '+max+' 的整数')}
 for(let [k,a,b] of [['lv',1,1400],['star',0,3],['core',0,7],['bond',1,40],['s0',1,10],['s1',1,10],['s2',1,10]])check(k,a,b)
 if(v.fav==='R'||v.fav==='SR')v.fav=+Object.keys(catalog.fav).find(k=>{let z=catalog.fav[k];return !z[2]&&z[3]===D[u.k].weapon&&z[4]===(v.fav==='R'?1:2)})
 applyLimits(u,v,has);for(let key of ['fav','cube']){
  if(!has(key)&&!has(key+'Lv'))continue
  let level=key+'Lv',lo=key==='cube'?1:0,item=(key==='cube'?catalog.cubes:catalog.fav)[v[key]]
  if(!v[key]){if(has(level))throw Error('请先选择'+titles[key]);v[level]=0;continue}
  if(key==='fav'&&item?.[2]&&(item[2]!==D[u.k].code||v.bond<30))throw Error('专属品需要匹配角色且好感达到 30');if(!item)throw Error('无法匹配'+titles[key])
  if(!has(level)&&(!old[key]||item[1]<v[level]))v[level]=lo
  if(v[level]<lo||v[level]>item[1]||!Number.isInteger(v[level]))throw Error(titles[level]+' 范围 '+lo+'–'+item[1])
 }
 for(let i=0;i<4;i++){
  let key='gear'+i,enh='enh'+i;if(lab.auto&&catalog.gear[old[key]]?.[3]!==10&&!has(key)){v[key]='T10';if(!has(enh))v[enh]=5;titles[key]=parts[i];titles[enh]=parts[i]+'强化'}
  if(!Object.keys(lab.patch).some(k=>k===key||k===enh||k.startsWith('opt'+i)||k.startsWith('tier'+i)))continue
  if(String(v[key]).startsWith('T'))v[key]=+Object.keys(catalog.gear).find(k=>{let z=catalog.gear[k];return z[1]===i&&z[2]===classes[D[u.k].role]&&z[3]===+v[key].slice(1)})
  let g=catalog.gear[v[key]]
  if(!g&&has(enh))throw Error('请先配置'+parts[i]+'装备')
  if(!g)v[enh]=0;else if(!v[enh])v[enh]=0
  if(g&&v[enh]>enhMax[g[3]]&&!has(enh))v[enh]=enhMax[g[3]];check(enh,0,g?enhMax[g[3]]:0)
  let used=new Set()
  for(let j=0;j<3;j++){
   let o='opt'+i+j,n='tier'+i+j
   if(!titles[o])titles[o]=parts[i]+' '+(j+1)+'行'
   if(!titles[n])titles[n]=parts[i]+' '+(j+1)+'行阶数'
   if(v[o]&&v[o]!=='none'&&g?.[3]!==10){
    if(has(o)||has(n))throw Error(parts[i]+' 需要 T10，请点「四件 T10 +5」或单独配置')
    v[o]='none'
   }
   if(v[o]==='none'||!v[o]){if(has(n)&&!has(o))throw Error('请先选择词条类型');if(v[o])v[n]=0;continue}
   if(used.has(v[o]))throw Error(parts[i]+' 同件词条不能重复')
   used.add(v[o]);if(!has(n)&&!v[n])v[n]=11;check(n,1,15)
  }
 }
 return v
}
function showVal(k,v){if(typeof v==='boolean')return v?'手动':'自动';if(v==null||v==='none')return '—';if(k.startsWith('opt'))return cats[v]?.[0]||'—';if(k.startsWith('gear'))return catalog.gear[v]?.[0]||'未装备';if(k==='fav'||k==='cube')return (k==='fav'?catalog.fav:catalog.cubes)[v]?.[0]||'无';return v}
function previewLab(){
 let pending=[],who='',hasPatch=k=>Object.hasOwn(lab.patch,k)&&!k.startsWith('tier')&&!k.startsWith('opt')
 try{
  if(!lab.chosen.size)throw Error('请勾选角色')
  for(let q of lab.chosen){
   who=D[q.u.k].name+' · ';let old=fields(q.u),v=resolveMember(q)
   let diff=Object.keys(v).filter(k=>old[k]!==v[k]&&!(old[k]==null&&[0,'none'].includes(v[k])&&!hasPatch(k))).map(k=>'<div>'+esc(titles[k]||k)+'　'+showVal(k,old[k])+' → <b>'+showVal(k,v[k])+'</b></div>')
   if(diff.length)pending.push({q,v,diff})
  }
 }catch(e){$('issue').textContent=who+e.message;return}
 if(!pending.length){$('issue').textContent='所选角色已符合当前配置，无需修改';return}
 lab.pending=pending
 modal('预览变更 · '+esc(owner(lab.b)),(lab.origin?'<div class="importNotice">'+esc(sets[lab.group].name)+'　·　只应用词条及必要的装备补齐</div>':'')+'<p>'+importCounts(pending)+'确认后写入草稿，保存草稿后本地生效。</p><div class="diffs">'+pending.map(({q,diff})=>'<section><h4>'+locationLabel(q)+'　'+D[q.u.k].name+'</h4>'+diff.join('')+'</section>').join('')+'</div>'+btn('返回调整','returnImport()')+btn('确认应用到草稿','applyLab()',true))
}
function applyLab(){snapshot();for(let {q,v} of lab.pending){let {lv,manual,manualBond,star,core,bond,s0,s1,s2,...extra}=v;if(q.reserve){reserveGear[q.reserve]=onlyGear(extra);continue}Object.assign(q.u,{lv,manual,manualBond,growth:[star,core,bond],s:[s0,s1,s2],extra})}if(lab.origin){finishImport();return}pop.close();draw();say('已调整 '+lab.pending.length+' 人 · 可撤销，保存后保留')}
function saveSquad(){addTeams([{name:labels()[r],note:'',t:team()}])}
function completeTeam(t){return t.length===5&&t.every(Boolean)&&new Set(t.map(u=>u.k)).size===5}
function addTeams(rows,duplicate=false){
 if(!rows.length||rows.some(v=>!completeTeam(v.t))){say('请先选择五人齐全的队伍');return}
 snapshot()
 for(let row of rows){
  let v=copy(row),base=(v.name||'未命名队伍').replace(/-复制\d+$/,'')||'未命名队伍',n=1
  v.name=v.name||base
  if(duplicate||book.some(x=>x.name===v.name)){
   do{v.name=base+'-复制'+n++}while(book.some(x=>x.name===v.name))
  }
  book.push(v)
 }
 draw();presets();pop.scrollTop=pop.scrollHeight
}
function libraryHead(info,actions){
 return '<div class="row" style="margin:10px 0 16px"><span>'+info+'</span><div class="end"></div>'+actions+'</div>'
}
function presets(){
 let current=esc(modesList[m])+' · '+esc(owner(s?active:-1))+' / 第 '+(r+1)+' 队'
 modal('队伍预设',libraryHead(current,(book.length?btn('＋ 添加队伍','editBook(-1)'):'')+btn('多选导入','importPage()')+btn('导入当前配队','saveSquad()',true))+
 (book.length?book.map((v,i)=>'<div class="preset row">'+tiny(v.t)+'<div style="max-width:280px;overflow-wrap:anywhere"><b>'+esc(v.name)+'</b><br>'+esc(v.note||'')+'</div><div class="end"></div>'+btn('编辑','editBook('+i+')')+btn('复制','addTeams([book['+i+']],true)')+btn('填入','fillBook('+i+')',true)+btn('删除','snapshot();book.splice('+i+',1);draw();presets()')+'</div>').join(''):
 '<button style="width:100%;padding:40px;border:2px dashed #93c8e6;background:white;color:#006ca5" onclick="editBook(-1)"><div style="font-size:36px">＋</div><span>添加队伍</span></button>')+'<p>导入和复制会新增独立预设。点击首页「保存草稿」保留修改。</p>')
}
function editBook(i){
 teamDraft=i<0?{name:'',note:'',t:blank()}:copy(book[i])
 startTeamPicker(i)
}
let importRows
function importPage(){
 importRows=[]
 let html=modesList.map((mode,z)=>{
  let rows=[-1,0,1,2,3].flatMap(b=>b===3&&z===2?[]:(b<0?state[z][0]:pool[b][z]).map((t,i)=>{
   if(!completeTeam(t))return ''
   let name=names[z][b+1][i],id=importRows.push({name,t,note:''})-1
   return '<label class="preset row" style="cursor:pointer;margin:3px 0"><input type="checkbox" value="'+id+'"><b style="width:165px">'+esc(owner(b))+' / '+(i+1)+' 队</b>'+tiny(t)+esc(name)+'</label>'
  })).join('')
  return rows?'<details open><summary style="cursor:pointer;padding:10px;background:#d9eaf6"><b>'+mode+'</b></summary>'+rows+'</details>':''
 }).join('')
 modal('多选导入', '<div style="padding:4px">'+libraryHead('只列出五人完整队伍 · 可跨场勾选',btn('返回列表','presets()')+btn('清空','bulkSelect(false)')+btn('全选','bulkSelect(true)')+'<button class="on" id="bulkOk" disabled onclick="addTeams(markedTeams())">导入所选 · 0</button>')+'</div><div id="imports" style="max-height:58vh;overflow:auto" onchange="bulkSelect()">'+(html||'暂无完整队伍')+'</div>')
 pop.scrollTop=0
}
function markedTeams(){return [...$('imports').querySelectorAll(':checked')].map(el=>importRows[el.value])}
function bulkSelect(check){
 if(check!==undefined)$('imports').querySelectorAll('input').forEach(el=>el.checked=check)
 let n=markedTeams().length
 $('bulkOk').disabled=!n;$('bulkOk').textContent='导入所选 · '+n
}
function groupHome(){
 modal('角色分组',libraryHead('共 '+groups.length+' 组　·　角色池 '+available.length+' 人',btn('编辑角色池','startPicker(false,-1)')+btn('＋ 新建分组','startPicker(false,-1);nameDialog(true)',true))+
 groups.map((v,i)=>'<div class="preset row">'+tiny(v.ids.slice(0,5).map(k=>({k})))+'<b>'+esc(v.name)+'</b>　'+v.ids.length+' 人<div class="end"></div>'+btn('编辑','startPicker(false,'+i+')')+'</div>').join('')+(!groups.length?'<p>暂无分组，点击「新建分组」命名并选择成员。</p>':''))
}
function setHome(){
 modal('词条预设',libraryHead('共 '+sets.length+' 组　·　应用时可按角色或分组多选',btn('＋ 新增预设组','editSet(-1)',true))+
 sets.map((v,i)=>'<div class="preset row"><div style="max-width:660px;overflow-wrap:anywhere"><b>'+esc(v.name)+'</b>　'+esc(v.note||'')+'<div style="max-width:100%;margin-top:6px;color:#45617e">'+esc(summarySet(v))+'</div></div><div class="end"></div>'+btn('编辑','editSet('+i+')')+btn('应用','startPicker(true,'+i+')',true)+'</div>').join(''))
}

function keepBook(i){let t=teamDraft.t;teamDraft.name=$('sn').value.trim();teamDraft.note=$('memo').value.trim()
 if(!teamDraft.name||t.includes(null)||new Set(t.map(u=>u.k)).size!==5){$('issue').textContent='请填写名称并选择五名不同角色';return}
 snapshot();if(i<0)book.push(teamDraft);else book[i]=teamDraft;draw();presets()}
function fillBook(i){
 modal('填入 · '+esc(book[i].name),'<div class="row"><select id="modePick" onchange="targetsForBook('+i+')">'+options(modesList.map((n,a)=>[a,n]),m)+'</select><select id="whoPick" onchange="targetsForBook('+i+')">'+options([-1,0,1,2,3].map(b=>[b,owner(b)]),s?active:-1)+'</select><select id="wherePick" onchange="compareBook('+i+')"></select></div><div id="compare"></div><p><label><input id="include" type="checkbox"> 同时替换练度</label>　默认保留目标队同角色练度，新成员使用初始练度。</p><p id="issue"></p>'+btn('返回列表','presets()')+btn('确认填入草稿','putBook('+i+')',true));targetsForBook(i)
}
function targetsForBook(i){
 let z=+$('modePick').value,b=+$('whoPick').value
 $('whoPick').lastElementChild.disabled=z===2
 if(z===2&&b===3){b=champBot;$('whoPick').value=b}
 $('wherePick').innerHTML=options(names[z][b+1].map((n,j)=>[j,'第 '+(j+1)+' 队 · '+n]),z===m?r:0);compareBook(i)
}
function destBook(){let z=+$('modePick').value,b=+$('whoPick').value,j=+$('wherePick').value;return {z,b,j,ts:b<0?state[z][0]:pool[b][z]}}
function compareBook(i){let {z,b,j,ts}=destBook(),t=book[i].t
 $('compare').innerHTML='<div class="preset row">当前 '+tiny(ts[j])+'　→　预设 '+tiny(t)+'</div>'
 $('issue').textContent=''
 if(z)ts.forEach((x,k)=>{if(k!==j)for(let u of t)if(x.some(v=>v?.k===u.k))$('issue').textContent=D[u.k].name+' 已在第 '+(k+1)+' 队，请先移出'})}
function putBook(i){if($('issue').textContent)return;let {z,b,j,ts}=destBook(),t=book[i].t
 snapshot();ts[j]=$('include').checked?copy(t):t.map(u=>copy(ts[j].find(v=>v?.k===u.k)??poolUnit(u.k,z,b)));names[z][b+1][j]=book[i].name
 pop.close();bind(b<0?(z===2?champBot:selected):b);navTo(z,b<0?0:1,j);say('预设已填入 · 可撤销')}






