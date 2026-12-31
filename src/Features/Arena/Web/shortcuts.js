function homeShortcuts(){
 const holder=document.querySelector(m===2?'.league':'.quick.right')
 holder.insertAdjacentHTML('afterbegin',btn('角色分组','groupHome()')+btn('词条预设','setHome()'))
}
function matchesInGroup(i){return lab.list.filter(q=>groups[i].ids.includes(q.u.k)&&available.includes(q.u.k))}
function groupSelectors(){
 return '<div class="pickGroups"><small>按分组选人 · 可叠加</small>'+groups.map((g,i)=>{
 let a=matchesInGroup(i),full=lab.groupMode&&a.length&&a.every(q=>lab.chosen.has(q))
 return '<button class="'+(full?'on':'')+'" '+(!a.length?'disabled':'')+' onclick="pickGroup('+i+')">'+esc(g.name)+' · '+a.length+'</button>'
 }).join('')+'<small>首次点选替换当前选择，再点取消</small></div>'
}
function pickGroup(i){
 if(!lab.groupMode){lab.chosen.clear();lab.groupMode=true}
 let a=matchesInGroup(i),remove=a.every(q=>lab.chosen.has(q))
 for(let q of a)if(remove)lab.chosen.delete(q);else lab.chosen.add(q)
 renderLab()
}
function gearShortcuts(){
 return '<div class="row"><b>批量导入 · 已选 '+lab.chosen.size+' 人</b><div class="end"></div>'+btn('四件 T10 +5','equipAll()')+'</div><div class="fastset">'+sets.map((x,i)=>btn(esc(x.name.replace(/^方案 .　/,'').replaceAll('4 ','')),'quickImport('+i+')',lab.preset===i)).join('')+'</div><small>点击方案预览。缺件或非 T10 补至 T10 +5，已有 T10 保留强化，空行清除旧词条。</small>'
}
function personalSelect(i){
 return '<select class="oneSet" aria-label="仅为'+esc(D[lab.list[i].u.k].name)+'导入词条" onclick="event.stopPropagation()" onchange="let v=this.value;this.value=\'\';if(v!==\'\')quickImport(+v,'+i+')">'+options([['','仅此角色 · 导入词条'],...sets.map((v,n)=>[n,v.name])],'')+'</select>'
}
function quickImport(i,index){
 const origin=lab,targets=index===undefined?[...origin.chosen]:[origin.list[index]]
 if(!targets.length){$('issue').textContent='请先选择角色或分组';return}
 const patch={}
 sets[i].rows.forEach((row,a)=>row.forEach(([type,level],b)=>{
  patch['opt'+a+b]=type||'none';patch['tier'+a+b]=level
  titles['opt'+a+b]=parts[a]+' · 第 '+(b+1)+' 行';titles['tier'+a+b]=parts[a]+' · 第 '+(b+1)+' 行阶数'
 }))
 lab={origin,b:origin.b,group:i,patch,auto:true,chosen:new Set(targets.map(({i,k,u,z,reserve})=>({i,k,u,z,reserve}))),targets}
 previewLab()
 if(!lab.pending)lab=origin
}
function returnImport(){if(lab.origin?.picker){lab=null;renderPicker();return}if(lab.origin)lab=lab.origin;renderLab()}
function finishImport(){if(lab.origin.picker){let count=lab.pending.length;lab=null;pop.close();draw();say("词条已更新 "+count+" 处 · 可撤销，保存草稿后保留");return}
 const {targets,origin,group,pending}=lab
 for(let q of targets)for(let key of Object.keys(q.gear||{}))if(/^(opt|tier)/.test(key))delete q.gear[key]
 lab=origin;lab.preset=group;draw();renderLab()
 $('issue').textContent='已导入 '+pending.length+' 人 · 写入当前草稿，关闭后可撤销或保存'
}


