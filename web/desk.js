'use strict';
const $=id=>document.getElementById(id);
const key=location.hash.slice(1)||sessionStorage.getItem('desk');
if(key){sessionStorage.setItem('desk',key); history.replaceState(null,'',location.pathname)}
const tabs=Array.from(document.querySelectorAll('[data-tab]'));
const picked=new Set(), jobs=new Map();
const bytes=n=>n>=1073741824?(n/1073741824).toFixed(2)+' GB':n>0&&n<1048576?Math.ceil(n/1024)+' KB':(n/1048576).toFixed(n?1:0)+' MB';
const icon=id=>'<svg class="ico" aria-hidden="true"><use href="#i-'+id+'"/></svg>';
const label=(node,id,text)=>{node.innerHTML=icon(id);node.append(document.createTextNode(text))};
let current,tab='all',busy=false,closed=false,loading=false,renderKey='',activeImport,failed=0,epoch=0;
let tip='',until=0,badTip=false,wantLogin=false,qrKey='',hiddenBatch=null,lastQueue='';
const errors={
  login:'扫码登录未成功，请检查网络后重新扫码。', expired:'二维码或验证码已过期，请刷新二维码。',code:'验证码有误，请重新输入。',
  skill:'请先在手机微信读书「我 → 设置 → 微信读书 Skill」获取 API Key，再重新扫码。',
  offline:'网络不可用，或登录状态已过期。请检查网络，必要时重新扫码。',signin:'请先扫码登录。',
  shelf:'书架刷新失败，已保留缓存。请检查网络和微信读书 Skill，或重新扫码。',unknown:'书架已有变化，请刷新后重试。',
  busy:'已有任务进行中。',command:'后台未能完成操作，请稍后再试。',batch:'本批下载意外停止，已保存的书仍可同步。'
};
const labels={waiting:'排队中',running:'获取目录',ok:'已下载',warning:'已下载 · 部分想法未更新',stopped:'已停止',skipped:'已有缓存，已跳过',
              catalog:'无法获取目录',storage:'保存失败',chapter:'章节不全',worker:'任务异常'};
const running=j=>j&&['waiting','checking','running'].includes(j.status);
const routes={personal:'个人书源 · 整本已校验',gutenberg:'古腾堡计划 · 整本已校验',existing:'已有整本文件',
  missing:'未找到整本 · 微信读书',notes:'包含划线和想法 · 微信读书',original:'微信读书 · 原模式',
  unavailable:'书源不可用 · 微信读书',metadata:'无法核对版本 · 微信读书',mismatch:'版本不符 · 微信读书',invalid:'校验未通过 · 微信读书'};
function sourceView(){
  const fast=$('fast').checked,notes=$('notes').checked;
  $('sourceInfo').textContent=notes?'包含划线和想法时直接从微信读书下载。':fast?
    '先查个人书源和古腾堡计划，版本不符时自动改用微信读书。':'使用微信读书原有下载方式。';
}
const failedJob=j=>j&&!running(j)&&!['ok','warning','skipped','stopped'].includes(j.status);
const isReady=b=>b.bytes>0&&!b.issue&&!b.onDevice&&!running(jobs.get(b.id));
const needs=b=>b.remote&&!b.bytes&&!b.onDevice;
const canPick=b=>isReady(b)||needs(b);
const ready=()=>current?.reader?.phase==='ready';
const locked=()=>busy||current?.pending||current?.reader?.active||current?.reader?.note==='refreshing';
function elem(tag,cls,value){
  const el=document.createElement(tag);if(cls)el.className=cls;
  if(value!=null)el.textContent=value;return el;
}
function notice(text,isBad=false){
  $('notice').textContent=text;$('notice').hidden=!text;$('notice').classList.toggle('bad',isBad)
}
function toast(message,isBad=false,seconds=6){
  tip=message;badTip=isBad;until=Date.now()+seconds*1000;notice(tip,isBad)
}
async function api(path,body){
  const r=await fetch('/'+path,{method:'POST',headers:{'X-Desk':key||''},body,cache:'no-store'});
  const result=await r.json();
  if(!r.ok)throw Error(result.error||'操作失败，请重试。');
  return result;
}
function readerNotice(s){
  const r=s.reader;

  if(s.warning)return notice(s.warning,true);
  if(s.running&&!r)return notice('正在连接本机下载服务…');
  if(r?.phase==='missing')return notice('微信读书插件未能加载，请检查电脑端安装。',true);
  if(Date.now()<until&&badTip)return notice(tip,true);
  if(r?.error)return notice(errors[r.error]||'请稍后重试。',true);
  if(r?.note==='refreshing')return notice('正在刷新微信读书书架…');
  if(r?.note==='preparing')return notice('正在匹配书源，核对版本和章节…');
  if(Date.now()<until)return notice(tip,badTip);
  notice('');
}
function clearQr(){
  qrKey='';$('qrCanvas').hidden=true;$('qrCanvas').width=1;
  $('otp').value='';$('codeForm').hidden=true;$('qrTime').textContent='';
}
function drawQr(rows){
  const n=rows.length;
  if(n<21||n>177||rows.some(row=>row.length!==n||/[^01]/.test(row)))return;
  const stamp=rows.join('');
  if(stamp===qrKey)return;
  const canvas=$('qrCanvas'), scale=Math.max(4,Math.floor(560/(n+8)));
  canvas.width=canvas.height=(n+8)*scale;
  canvas.style.width='268px';
  const ctx=canvas.getContext('2d');
  ctx.fillStyle='#fff';ctx.fillRect(0,0,canvas.width,canvas.height);ctx.fillStyle='#101612';
  rows.forEach((row,y)=>{for(let x=0;x<n;x++)if(row[x]==='1')ctx.fillRect((x+4)*scale,(y+4)*scale,scale,scale)});
  canvas.hidden=false;qrKey=stamp;
}
function authView(s){
  const r=s.reader, dialog=$('auth');
  if(r?.phase==='auth')wantLogin=true;
  if(!wantLogin)return;
  if(!dialog.open)dialog.showModal();
  const expired=r?.expires&&Date.now()>=r.expires*1000;
  const qr=r?.phase==='auth'&&Array.isArray(r.qr)&&!expired;
  const code=!!r?.otp;
  const wait=busy||s.pending;
  if(!wait&&ready()&&!r.error){
    dialog.close();clearQr();wantLogin=false;picked.clear();return;
  }
  $('authTitle').textContent=code?'输入手机验证码':'微信扫码登录';
  $('qrHint').classList.toggle('bad',!!r?.error||!!s.warning);
  $('qrHint').textContent=s.warning||errors[r?.error]||(expired?errors.expired:code?'请输入手机显示的四位验证码。':qr?'用手机微信扫一扫，按手机提示确认登录。':r?.note==='confirming'?'正在确认登录…':'正在获取二维码…');
  if(qr){
    drawQr(r.qr);
    $('qrTime').textContent='有效期约 '+Math.ceil(r.expires-Date.now()/1000)+' 秒';
  }else if(qrKey)clearQr();
  if(code&&$('codeForm').hidden){$('codeForm').hidden=false;$('otp').focus()}
  $('codeForm').hidden=!code;$('verify').disabled=wait;
  $('newQR').disabled=wait||!s.running||r?.note==='confirming';
  $('cancelQR').disabled=wait;
}
async function perform(action,payload){
  if(busy||closed)return false;
  busy=true;epoch++;until=0;selection();
  if(action==='login'){
    wantLogin=true;clearQr();
    if(!$('auth').open)$('auth').showModal();
    $('qrHint').textContent='正在获取二维码…';$('qrHint').classList.remove('bad');
  }
  let ok=false;
  try{
    await api('reader?action='+action,payload);
    if(action==='cancel'){wantLogin=false;clearQr();$('auth').close()}
    ok=true;
  }catch(e){toast(e.message,true);if(wantLogin)$('qrHint').textContent=e.message}
  finally{busy=false;renderKey='';await refresh()}
  return ok;
}
function selection(){
  if(!current)return;
  const chosen=current.books.filter(b=>picked.has(b.id)), canSend=chosen.filter(isReady);
  const toGet=chosen.filter(needs),size=canSend.reduce((sum,b)=>sum+b.bytes,0);
  const device=current.device;
  const noSpace=device.connected&&size+8388608>device.free;
  $('num').textContent=canSend.length;$('totalSize').textContent=bytes(size);
  $('selectionInfo').textContent='已选 '+chosen.length+' 本';
  $('clear').hidden=!chosen.length;$('clear').disabled=busy;
  $('notes').disabled=locked();
  $('fast').disabled=busy||locked();$('addSources').disabled=busy||locked();
  $('sourceCount').textContent='个人书源 · '+(current.sources||0)+' 本';
  $('download').disabled=locked()||!ready()||!toGet.length;
  label($('download'),'down',toGet.length?'下载所选 '+toGet.length+' 本':'下载所选');
  $('sync').disabled=busy||!canSend.length||!device.connected||!!device.shelfError||noSpace;
  const missing=current.books.filter(b=>b.repairable).length;
  $('repair').hidden=!missing;
  $('repair').disabled=busy||!device.connected||!!device.shelfError;
  $('repair').textContent='补登记到本地书架 · '+missing+' 本';
  if(!busy)label($('sync'),'sync',noSpace?'Kindle 空间不足':'同步到 Kindle');
  $('pickReady').hidden=!current.books.some(b=>isReady(b)&&!picked.has(b.id));
  $('pickReady').disabled=busy;
  const visible=filtered().filter(canPick);
  $('all').hidden=!visible.length;$('all').disabled=busy;
  $('all').textContent=visible.every(b=>picked.has(b.id))?'取消全选':'全选';
  $('connect').disabled=locked()||(current.running&&!current.reader);
  $('more').disabled=locked();
  $('quit').disabled=locked()||wantLogin;
}
function filtered(){
  const q=$('search').value.trim().toLowerCase();
  return (current?.books||[]).filter(b=>(tab==='all'||(tab==='ready'?isReady(b):tab==='need'?needs(b):b.onDevice))&&
    (b.title+' '+b.author).toLowerCase().includes(q))
}
function progressBar(job){
  const bar=elem('progress');bar.max=job.total||1;
  bar.value=job.current||0;bar.setAttribute('aria-label','已下载章节');return bar;
}
function status(job){
  if(job.status==='checking')return '匹配并校验整本';
  return job.status==='running'&&job.total?(job.current===job.total?'正在打包':job.current+' / '+job.total+' 章'):(labels[job.status]||'下载失败');
}
function taskView(){
  const r=current.reader, all=Array.from(jobs.values()),queue=$('queue');
  queue.hidden=!all.length||(!r?.active&&hiddenBatch===r?.batchId);
  if(queue.hidden){lastQueue='';return}
  const inFlight=all.filter(j=>j.status==='running'||j.status==='checking'),waiting=all.filter(j=>j.status==='waiting');
  const failures=all.filter(failedJob),saved=all.filter(j=>['ok','warning'].includes(j.status));
  const stopped=all.filter(j=>j.status==='stopped');
  const skipped=all.filter(j=>j.status==='skipped');
  $('queueTitle').textContent=r.active?(r.note==='stopping'?'正在停止…':'下载进度'):'下载结果';
  $('stop').hidden=!r.active;$('stop').disabled=busy||current.pending||r.note==='stopping';
  $('retry').hidden=r.active||!failures.length;$('retry').disabled=locked()||!ready();
  $('dismiss').hidden=!!r.active;
  $('queueSummary').textContent=[
    '已下载 '+saved.length+' / '+all.length,
    inFlight.length?'进行中 '+inFlight.length:'',waiting.length?'排队 '+waiting.length:'',
    failures.length?'失败 '+failures.length:'',stopped.length?'停止 '+stopped.length:'',skipped.length?'跳过 '+skipped.length:''
  ].filter(Boolean).join(' · ');
  const next=JSON.stringify(all);if(next===lastQueue)return;lastQueue=next;
  const map=new Map(current.books.map(b=>[b.id,b.title])),list=document.createDocumentFragment();
  for(const job of [...inFlight,...failures,...waiting,...stopped,...skipped,...saved]){
    const box=elem('div','job'+(failedJob(job)?' bad':'')),line=elem('div','heading');
    const title=elem('strong','',map.get(job.id)||'书籍');title.title=title.textContent;
    line.append(title,elem('span','small',status(job)));box.append(line);
    if(job.status==='running')box.append(progressBar(job));
    const m=job.metrics,detail=[];
    if(routes[job.route])detail.push(routes[job.route]);
    if(job.seconds>0)detail.push('用时 '+job.seconds+' 秒');
    if(detail.length)box.append(elem('div','route'+(['personal','gutenberg'].includes(job.route)?' fast':''),detail.join(' · ')));
    if(m?.calls){
      const sec=n=>(n/1000).toFixed(1)+' 秒';
      const info=elem('div','route',m.calls+' 次请求 · 复用 '+m.reused+' 次 · 网络 '+sec(m.network));
      info.title='阅读页 '+sec(m.page)+'，章节 '+sec(m.text)+'，其他 '+sec(m.other)+'，打包 '+sec(m.pack);
      box.append(info);
    }
    list.append(box);
  }
  $('queueItems').replaceChildren(list);
}
async function download(books){
  const ids=books.filter(needs).map(b=>b.id);if(!ids.length||locked())return;
  for(const id of ids)picked.add(id);
  hiddenBatch=null;$('result').hidden=true;
  await perform('download',JSON.stringify({ids,notes:$('notes').checked,fast:$('fast').checked}));
}
function renderBooks(){
  if(!current)return;
  const books=filtered();
  $('count').textContent=current.books.length;
  $('items').hidden=!books.length;$('empty').hidden=!!books.length;
  $('bulk').hidden=!current.books.length;
  $('emptyBtn').hidden=!current.books.length;
  if(!books.length){
    const has=current.books.length>0;
    $('emptyTitle').textContent=has?'没有符合条件的书':ready()?'书架暂时为空':'连接你的微信读书书架';
    $('emptyText').textContent=has?(tab==='ready'?'完整下载后就能在这里勾选同步。':tab==='sent'?'连接 Kindle 后，可以查看设备已有的书。':'换个关键词或切换到全部。'):ready()?'在手机上加入想读的书，再点击刷新书架。':'请点击登录，用手机微信扫描网页二维码。';
  }
  const list=document.createDocumentFragment();
  for(const b of books){
    const row=elem('div','book'),input=elem('input'),job=jobs.get(b.id);
    input.type='checkbox';input.checked=picked.has(b.id);input.disabled=!canPick(b)||busy;
    row.classList.toggle('picked',input.checked);row.classList.toggle('pickable',!input.disabled);
    input.setAttribute('aria-label','选择 '+b.title);
    input.onchange=()=>{if(input.checked)picked.add(b.id);else picked.delete(b.id);row.classList.toggle('picked',input.checked);selection()};
    const cover=elem('span','spine',Array.from(b.title)[0]||'书');
    cover.style.background=['#9a604c','#42665b','#455c76','#897549','#617874','#886070'][Array.from(b.id).reduce((a,c)=>(a*31+c.charCodeAt(0))%6,0)];
    cover.setAttribute('aria-hidden','true');
    const meta=elem('div','meta'),name=elem('strong','',b.title);name.title=b.title;
    meta.onclick=cover.onclick=()=>input.click();
    const desc=[b.author,b.bytes?bytes(b.bytes):'',routes[b.source]||(b.local?'本地 EPUB':b.chapters?b.chapters+' 章':'')].filter(Boolean).join(' · ');
    meta.append(name,elem('span','',desc||'微信读书'));
    if(b.issue)meta.append(elem('span','note bad',b.issue));
    row.append(input,cover,meta);
    if(b.onDevice)row.append(elem('span','status',b.registered?'已入书架':b.repairable?'待补登记':'设备有文件'));
    else if(running(job)){
      const block=elem('div','task',status(job));if(job.status==='running')block.append(progressBar(job));row.append(block);
    }else if(isReady(b))row.append(elem('span','status on','可同步'));
    else{
      if(failedJob(job)||job?.status==='skipped')meta.append(elem('span','note bad',status(job)));
      const imp=elem('button','import','配对 EPUB');
      imp.onclick=()=>{activeImport=b;$('pairText').textContent='将本地文件关联到《'+b.title+'》'+(b.author?'（'+b.author+'）':'')+'。';$('attach').showModal()};
      imp.disabled=locked();row.append(imp);
      if(b.remote){
        const down=elem('button','action');label(down,'down',failedJob(job)?'重试':'下载');
        down.disabled=locked()||!ready();down.onclick=()=>download([b]);row.append(down);
      }
    }
    list.append(row);
  }
  $('items').replaceChildren(list);selection()
}
function draw(s){
  current=s;
  const d=s.device,r=s.reader;
  jobs.clear();
  if(Array.isArray(r?.jobs))for(const j of r.jobs)jobs.set(j.id,j);
  $('deviceStatus').classList.toggle('on',d.connected);
  $('deviceStatus').textContent=d.connected?'已连接':'未连接';
  $('deviceName').textContent=d.model+(d.connected?' · '+d.drive:'');
  $('deviceInfo').textContent=d.connected?(d.shelfError||'剩余空间 '+bytes(d.free)+'，已入本地书架 '+s.books.filter(b=>b.registered).length+' 本。'):d.reason;
  const starting=s.running&&!r;
  $('intro').textContent=ready()?'勾选想读的书，自动匹配书源、校验文件，下载后可同步到 Kindle。':starting?'正在连接本地下载服务，已有书籍仍可查看。':'用手机微信扫码，在本页选书、下载并同步。';
  label($('connect'),ready()||!s.running?'sync':'login',starting?'正在启动…':!s.running?'重新连接':ready()?'刷新书架':'登录微信读书');
  $('more').hidden=!ready();
  for(const id of picked)if(!s.books.some(b=>id===b.id&&(canPick(b)||running(jobs.get(id)))))picked.delete(id);
  authView(s);taskView();
  const next=JSON.stringify([s.books,!!busy,s.pending,r?.phase,r?.note,r?.jobs,s.running,d.connected]);
  if(renderKey!==next){renderKey=next;renderBooks()}else selection();
  readerNotice(s);
}
async function refresh(){
  if(closed||busy||loading)return;
  loading=true;const token=epoch;
  try{
    const s=await api('state');
    if(!busy&&!closed&&token===epoch)draw(s);failed=0
  }catch(e){if(++failed>1||!current)notice('暂时无法连接本地工具，请重新双击书渡。',true)}
  finally{loading=false}
}
function result(text,bad=false){
  $('result').hidden=false;$('result').textContent=text;$('result').classList.toggle('bad',bad);
}
async function repair(){
  if(busy||!current?.device.connected||current.device.shelfError)return;
  busy=true;epoch++;renderBooks();
  result('正在核对设备上的 EPUB 并补登记，请勿拔线…');
  try{
    const {count,skipped}=await api('repair?drive='+encodeURIComponent(current.device.drive));
    result('已补登记 '+count+' 本。'+(skipped?'另有 '+skipped+' 本内容不同，已保留原书。':'可在安全弹出后打开本地书架。'),!!skipped);
    if(count)$('after').open=true;
  }catch(e){result(e.message,true)}
  finally{busy=false;renderKey='';await refresh()}
}
async function sync(){
  if(busy||!current?.device.connected)return;
  const queue=current.books.filter(b=>picked.has(b.id)&&isReady(b));
  if(!queue.length)return;
  busy=true;epoch++;renderBooks();
  const meter=$('syncProgress');meter.max=queue.length;meter.value=0;meter.hidden=false;
  let succeeded=0,problems=[],sender=current.device.drive;
  try{
    for(const b of queue){
      label($('sync'),'sync','同步中 '+(succeeded+problems.length+1)+' / '+queue.length);
      result('正在传输并校验《'+b.title+'》…');
      try{
        await api('sync?id='+encodeURIComponent(b.id)+'&drive='+encodeURIComponent(sender));
        picked.delete(b.id);succeeded++;
      }catch(e){problems.push('《'+b.title+'》'+e.message)}
      meter.value=succeeded+problems.length;
    }
    result(['已校验 '+succeeded+' 本并加入本地书架。'+(problems.length?'未完成 '+problems.length+' 本。':'请安全弹出 Kindle。'),...problems].join('\n'),!!problems.length);
    if(succeeded)$('after').open=true;
  }finally{busy=false;meter.hidden=true;renderKey='';await refresh()}
}
$('connect').onclick=()=>perform(!current.running?'start':ready()?'refresh':'login');
$('more').onclick=$('newQR').onclick=()=>perform('login');
$('cancelQR').onclick=()=>perform('cancel');
$('auth').oncancel=e=>{e.preventDefault();if(!$('cancelQR').disabled)perform('cancel')};
$('codeForm').onsubmit=e=>{e.preventDefault();const value=$('otp').value;$('otp').value='';perform('verify',value)};
$('help').onclick=()=>$('guide').showModal();
$('closeGuide').onclick=$('okGuide').onclick=()=>$('guide').close();
$('cancelImport').onclick=()=>$('attach').close();
$('choose').onclick=()=>{$('attach').close();$('file').value='';$('file').click()};
$('file').onchange=async()=>{
  const file=$('file').files[0];
  if(!file||!activeImport||busy)return;
  if(!file.name.toLowerCase().endsWith('.epub')||file.size>400000000)return toast('请选择 400 MB 以内的 EPUB 文件。',true);
  busy=true;epoch++;notice('正在核对 EPUB…');
  try{await api('import?id='+encodeURIComponent(activeImport.id),file);picked.add(activeImport.id);toast('配对成功，可以同步到 Kindle。')}
  catch(e){toast(e.message,true)}
  finally{busy=false;renderKey='';await refresh()}
};
$('sync').onclick=sync;
$('repair').onclick=repair;
$('fast').checked=localStorage.getItem('preferWhole')!=='off';
$('fast').onchange=()=>{localStorage.setItem('preferWhole',$('fast').checked?'on':'off');sourceView()};
$('notes').onchange=sourceView;
sourceView();
$('addSources').onclick=()=>{$('sourceFiles').value='';$('sourceFiles').click()};
$('sourceFiles').onchange=async()=>{
  const files=Array.from($('sourceFiles').files||[]);
  if(!files.length||busy||locked())return;
  const note=$('sourceReport');note.hidden=false;note.classList.remove('bad');
  busy=true;epoch++;renderBooks();
  let ok=0,errors=0;
  try{
    for(const file of files){
      note.textContent='校验个人书源 '+(ok+errors+1)+' / '+files.length;
      try{
        if(!/\.epub$/i.test(file.name)||file.size>400000000)throw Error();
        await api('source',file);ok++;
      }catch(e){errors++}
    }
    note.classList.toggle('bad',!!errors);
    note.textContent='通过校验 '+ok+' 本，重复文件自动跳过。'+(errors?'另有 '+errors+' 本无法导入，请检查加密、目录或资源。':'');
  }finally{busy=false;renderKey='';await refresh()}
};
$('search').oninput=renderBooks;
for(const t of tabs)t.onclick=()=>{
  tab=t.dataset.tab;for(const x of tabs)x.setAttribute('aria-selected',x===t?'true':'false');
  $('items').scrollTop=0;renderBooks();
};
$('emptyBtn').onclick=()=>{$('search').value='';tabs[0].click()};
$('all').onclick=()=>{
  const eligible=filtered().filter(canPick);
  const clear=eligible.every(b=>picked.has(b.id));
  for(const b of eligible)if(clear)picked.delete(b.id);else picked.add(b.id);
  renderBooks()
};
$('pickReady').onclick=()=>{for(const b of current.books)if(isReady(b))picked.add(b.id);renderBooks()};
$('clear').onclick=()=>{picked.clear();renderBooks()};
$('download').onclick=()=>download(current.books.filter(b=>picked.has(b.id)));
$('stop').onclick=()=>$('confirmStop').showModal();
$('stay').onclick=()=>$('confirmStop').close();
$('stopNow').onclick=()=>{$('confirmStop').close();perform('stop')};
$('retry').onclick=()=>download(current.books.filter(b=>failedJob(jobs.get(b.id))));
$('dismiss').onclick=()=>{hiddenBatch=current.reader.batchId;taskView()};
$('quit').onclick=async()=>{
  if(locked())return;
  busy=true;epoch++;selection();
  try{
    await api('quit');closed=true;clearInterval(timer);sessionStorage.removeItem('desk');clearQr();
    $('app').hidden=true;$('done').hidden=false;
  }catch(e){toast(e.message,true)}
  finally{busy=false;if(!closed)selection()}
};
const timer=setInterval(refresh,1050);
refresh();
