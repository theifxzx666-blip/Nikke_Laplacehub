let picker,reserveGear={}
const gearKey=(k,z,b)=>[z,b,k].join(':')
function onlyGear(v){return Object.fromEntries(Object.entries(v).filter(([k])=>/^(gear|enh|opt|tier)\d/.test(k)))}
function poolUnit(k,z,b){let u=unit(k),v=reserveGear[gearKey(k,z,b)];if(v)u.extra=copy(v);return u}
function locationLabel(q){return (q.z===undefined?'':modesList[q.z]+' · ')+(q.reserve?'待编入':('队 '+(q.i+1)+' · P'+(q.k+1)))}
function importCounts(pending){
 if(!lab.origin?.picker)return '已选 '+lab.chosen.size+' 人，实际修改 '+pending.length+' 人。'
 const n=pending.filter(x=>x.q.reserve).length
 return '已选 '+picker.selected.size+' 名角色，变更 '+(pending.length-n)+' 个站位、'+n+' 份待编入配置。'
}
function managePool(){groupHome()}
function startPicker(gear,index){
 let b=home?(def?3:-1):(s?active:-1)
 picker={gear,index,b,z:m,source:gear?'in':'all',query:'',burst:'',chosen:new Map(),draft:copy(groups)}
 pickDraft(index)
}
function pickDraft(index){
 let a=picker
 if(a.gear&&a.selected){a.index=index;renderPicker();return}
 a.index=index
 if(!a.chosen.has(index))a.chosen.set(index,new Set(a.gear?[]:index<0?available:a.draft[index].ids))
 a.selected=a.chosen.get(index)
 a.source=a.gear?'in':'all';a.query='';a.burst=''
 renderPicker()
}
function backToPresets(){setHome()}
function nameDialog(fresh){
 const a=picker
 modal(fresh?'新建角色分组':'编辑分组名称','<p>命名后进入角色池，点击角色或从参战阵容批量加入。</p><input id="draftName" maxlength="20" placeholder="例如：竞技场速攻" value="'+(fresh?'':esc(a.draft[a.index].name))+'"><p id="issue"></p>'+btn('返回',fresh?'groupHome()':'renderPicker()')+btn(fresh?'创建并选人':'确认改名','nameGroup('+fresh+')',true))
 $('draftName').focus();$('draftName').onkeydown=e=>{if(e.key==='Enter')nameGroup(fresh)}
}
function nameGroup(fresh){
 let a=picker,n=$('draftName').value.trim()
 if(!n||a.draft.some((v,i)=>v.name===n&&(fresh||i!==a.index))){$('issue').textContent='请填写未使用的分组名称';return}
 if(fresh){a.draft.push({name:n,ids:[]});pickDraft(a.draft.length-1)}else{a.draft[a.index].name=n;renderPicker()}
}
function removeGroup(){
 let a=picker
 a.draft.splice(a.index,1)
 let moved=new Map()
 for(let [i,x] of a.chosen)if(i!==a.index)moved.set(i>a.index?i-1:i,x)
 a.chosen=moved;pickDraft(a.draft.length?0:-1)
}
function saveGroups(){
 let a=picker;snapshot()
 groups=a.draft.map((g,i)=>({name:g.name,ids:[...(a.chosen.get(i)||g.ids)]}))
 if(a.chosen.has(-1))available=[...a.chosen.get(-1)]
 groupIdx=a.index;draw();groupHome();say('角色池和分组已更新 · 保存草稿后保留')
}
function arenaSlots(z,b){
 if(b===3&&z===2)return []
 return (b<0?state[z][0]:pool[b][z]).flatMap((t,i)=>t.map((u,k)=>({u,z,i,k})).filter(q=>q.u))
}
function listSlots(){let a=picker;return (a.z===3?[0,1,2]:[a.z]).flatMap(z=>arenaSlots(z,a.b))}
function setScope(z,b){
 const a=picker
 a.z=z===2&&b===3?m===2?0:m:z;a.b=b;a.query='';a.burst=''
 if(a.gear){a.chosen.clear();a.selected=new Set();a.chosen.set(a.index,a.selected)}
 a.source='in';renderPicker()
}
function setSource(key){picker.source=key;picker.query='';picker.burst='';renderPicker()}
function renderPicker(){
 if(picker.team){teamPickerView();return}
 const a=picker,gear=a.gear,items=gear?sets:a.draft,activeItem=items[a.index],ownerNames=[-1,0,1,2,...(a.z===2?[]:[3])]
 let entry=(name,i,sub)=>'<button class="pickPlan '+(i===a.index?'active':'')+'" onclick="pickDraft('+i+')"><b>'+esc(name)+'</b><small title="'+esc(sub)+'">'+esc(sub)+'</small></button>'
 const first=gear?'词条方案':'目标分组',action=gear?'预览应用':'保存分组与角色池'
 modal(gear?'词条预设':'角色分组',
 '<div class="pickerTop"><b>01　'+first+'</b>'+btn(gear?'＋ 新增预设组':'＋ 新建分组',gear?'editSet(-1)':'nameDialog(true)',true)+(a.index>=0?btn(gear?'编辑方案':'改名',gear?'editSet('+a.index+')':'nameDialog(false)'):'')+(!gear&&a.index>=0?btn('删除组','removeGroup()'):'')+'<span class="end"></span><small>'+(gear?'编辑方案不会改动已应用的角色':'可从已有分组或实战编队选人')+'</small></div>'+
 '<div class="plans">'+(gear?'':entry('角色池',-1,'管理可用角色'))+items.map((v,i)=>entry(v.name,i,gear?summarySet(v):(a.chosen.get(i)?.size??v.ids.length)+' 名角色')).join('')+'</div>'+
 '<div class="pickerTop scope"><b>02　选择角色</b><select id="pickerOwner" aria-label="应用对象" onchange="setScope(picker.z,+this.value)">'+options(ownerNames.map(i=>[i,owner(i)]),a.b)+'</select>'+[...modesList,'三场参战'].map((n,i)=>a.b===3&&i===2?'':btn(n.replace('竞技场',''),'setScope('+i+',picker.b)',i===a.z)).join('')+'</div>'+
 '<div class="pickerTabs">'+btn('参战角色',"setSource(\'in\')",a.source==='in')+btn('全部角色',"setSource(\'all\')",a.source==='all')+itemsForSource().map((v,i)=>btn(esc(v.name),'setSource('+i+')',a.source===i)).join('')+btn('已选',"setSource(\'picked\')",a.source==='picked')+'</div>'+
 '<div class="pickerTop filterLine"><input id="pickSearch" placeholder="搜索角色、企业、超标准" value="'+esc(a.query)+'" oninput="picker.query=this.value;tiles7()"><select aria-label="爆裂筛选" onchange="picker.burst=this.value;tiles7()">'+options([['','全部阶段'],['1','爆裂 I'],['2','爆裂 II'],['3','爆裂 III'],['p','全阶段']],a.burst)+'</select><small id="found"></small><div class="end"></div>'+btn('全选当前','mark7(1)')+btn('移出当前','mark7(0)')+btn('清空已选','picker.selected.clear();tiles7()')+'</div>'+
 '<div id="pickCards"></div><div id="basket"></div><div class="pickerTop pickBottom"><span id="issue"></span><div class="end"></div><b id="amount"></b>'+btn('返回列表',gear?'setHome()':'groupHome()')+btn(action,gear?'goImport()':'saveGroups()',true)+'</div>')
 pop.className='picker7';tiles7();pop.querySelector('.pickPlan.active')?.scrollIntoView({block:'nearest',inline:'nearest'})
}
function itemsForSource(){return picker.gear?groups:picker.draft}
function tiles7(){
 const a=picker,hits=listSlots(),participating=[...new Set(hits.map(q=>q.u.k))],all=a.gear?available:keys
 let src=a.source==='in'?participating:a.source==='all'?all:a.source==='picked'?[...a.selected]:[...(a.gear?groups[a.source].ids:a.chosen.get(a.source)||a.draft[a.source].ids)]
 if(a.team&&a.source!=='in')src=src.filter(k=>available.includes(k))
 if(a.gear)src=src.filter(k=>a.z===3?participating.includes(k):all.includes(k)||participating.includes(k))
 a.visible=src.filter(k=>(D[k].name+D[k].en+classification(k)).toLowerCase().includes(a.query.trim().toLowerCase())&&(!a.burst||D[k].burst===a.burst||D[k].burst==='p'))
 $('found').textContent=a.visible.length+' 名'
 $('pickCards').innerHTML=a.visible.map(k=>{
 const found=hits.filter(q=>q.u.k===k),u=found[0]?.u??poolUnit(k,a.z,a.b)
 let flag=found.length>1?found.length+' 个站位':found.length?'队 '+(found[0].i+1)+' · P'+(found[0].k+1):a.gear?'待编入':''
 return '<div class="pickTile '+(a.selected.has(k)?'selected':'')+'" data-key="'+k+'">'+card(u,"toggle7('"+k+"')")+'<small>'+flag+'</small></div>'
 }).join('')||'<p>当前筛选没有角色，可切换来源或清空搜索。</p>'
 paintSelection()
}
function toggle7(k){
 if(picker.team){let j=teamDraft.t.findIndex(v=>v?.k===k);if(j<0)teamDraft.t[picker.slot]=unit(k);else exchange(teamDraft.t,j,picker.slot);picker.slot=(picker.slot+1)%5;refreshTeam();return}
 let a=picker
 if(a.selected.has(k))a.selected.delete(k);else a.selected.add(k)
 if(a.source==='picked'||(!a.gear&&a.index===a.source)){tiles7();return}
 $('pickCards').querySelector('[data-key="'+k+'"]').classList.toggle('selected',a.selected.has(k));paintSelection()
}
function mark7(yes){for(let k of picker.visible)if(yes)picker.selected.add(k);else picker.selected.delete(k);tiles7()}
function paintSelection(){
 if(picker.team)return
 let a=picker
 $('basket').innerHTML=[...a.selected].map(k=>btn(esc(D[k].name)+' ×',"toggle7('"+k+"')")).join('')||'<small>点击卡片多选，或切换分组后点「全选当前」</small>'
 $('amount').textContent='已选 '+a.selected.size+' 人'
 $('issue').textContent=a.gear?(a.z===3?'仅修改三场实际参战站位':'同名站位一起应用，待编入角色下次上阵时继承'):'目标 · '+(a.draft[a.index]?.name||'角色池')
 if(!a.gear)document.querySelectorAll('.pickPlan.active small').forEach(v=>v.textContent=a.selected.size+' 名角色')
}
function goImport(){
 const a=picker,hits=listSlots(),targets=[]
 for(let k of a.selected){
  let matches=hits.filter(q=>q.u.k===k)
  if(matches.length)targets.push(...matches)
  else if(a.z!==3)targets.push({u:poolUnit(k,a.z,a.b),z:a.z,reserve:gearKey(k,a.z,a.b)})
 }
 lab={picker:true,b:a.b,chosen:new Set(targets)}
 quickImport(a.index)
}

function startTeamPicker(i){
 picker={team:true,id:i,index:-2,b:s?active:-1,z:m,source:'all',query:'',burst:'',draft:groups,chosen:new Map(),slot:0}
 teamPickerView()
}
function teamPickerView(){
 let a=picker
 modal(a.id<0?'添加队伍':'编辑队伍预设','<div class="pickerTop"><b>01　预设队伍</b><input id="sn" maxlength="40" placeholder="队伍名称" oninput="teamDraft.name=this.value" value="'+esc(teamDraft.name)+'"><input id="memo" class="wide" placeholder="备注" oninput="teamDraft.note=this.value" value="'+esc(teamDraft.note||'')+'">'+btn('载入当前队','teamDraft.t=copy(team());refreshTeam()')+'</div><div class="plans" id="teamSlots"></div><div class="pickerTop scope"><b>02　选择角色</b>'+[...modesList,'三场参战'].map((v,i)=>a.b===3&&i===2?'':btn(v.replace('竞技场',''),'setScope('+i+',picker.b)',i===a.z)).join('')+'<small>点击下方角色替换选中站位，已有成员则交换位置</small></div><div class="pickerTabs">'+btn('参战角色',"setSource(\'in\')",a.source==='in')+btn('全部角色',"setSource(\'all\')",a.source==='all')+groups.map((v,i)=>btn(esc(v.name),'setSource('+i+')',a.source===i)).join('')+'</div><div class="pickerTop filterLine"><input id="pickSearch" value="'+esc(a.query)+'" placeholder="搜索角色、企业、超标准" oninput="picker.query=this.value;tiles7()"><select onchange="picker.burst=this.value;tiles7()">'+options([['','全部阶段'],['1','爆裂 I'],['2','爆裂 II'],['3','爆裂 III'],['p','全阶段']],a.burst)+'</select><small id="found"></small></div><div id="pickCards"></div><div class="pickerTop pickBottom"><span id="issue"></span><div class="end"></div>'+btn('返回列表','presets()')+btn('保存预设','keepBook('+a.id+')',true)+'</div>')
 pop.className='picker7';refreshTeam()
}
function refreshTeam(){
 picker.selected=new Set(teamDraft.t.filter(Boolean).map(u=>u.k))
 $('teamSlots').innerHTML=teamDraft.t.map((u,i)=>'<button class="pickPlan squadMember '+(i===picker.slot?'active':'')+'" onclick="picker.slot='+i+';refreshTeam()">'+(u?tiny([u]):'')+'<div><b>P'+(i+1)+' · '+(u?esc(D[u.k].name):'空')+'</b><small>'+(u?'Lv.'+u.lv+'　'+u.s.join('/'):'请选择')+'</small></div></button>').join('')
 $('issue').textContent='正在编辑 P'+(picker.slot+1)
 tiles7()
}

