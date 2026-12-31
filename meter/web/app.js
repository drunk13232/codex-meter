import {pad,iso,date,shift,days,decode,analyze,chartPeriod,summarize,buckets,csv} from './stats.js'
import {traceReport,traceExport,traceView,traceTypes,traceMetrics,spanLabel,tracePageSize} from './trace.js'
import {windows,activeTimer,duration,stamp,interval,decodeActivity,liveReport,sliceOf,liveRanges,liveView,pointText,livePageSize} from './live.js'
import {candidates,pickList,comparison,comparisonView,pairOptions,comparisonCsv} from './measure.js'
import {Reports} from './reports.js'
import {RankingPage} from './ranking.js'

const $=s=>document.querySelector(s)
const html=s=>String(s??'').replaceAll('&','&amp;').replaceAll('<','&lt;').replaceAll('>','&gt;').replaceAll('"','&quot;').replaceAll("'","&#39;")
const paths={
 restart:'M12 2v9M7 5a9 9 0 1 0 10 0',
 orb:'M12 3a9 9 0 1 0 9 9M12 8a4 4 0 1 0 4 4M21 3l-6 6m0-5v5h5',
 singles:'M4 6h2m4 0h10M4 12h2m4 0h7M4 18h2m4 0h4',
 report:'M5 3h10l4 4v14H5zM14 3v5h5M8 17v-3m4 3v-6m4 6v-4',
 threads:'M7 3h10v6H7zM12 9v4M6 16v-3h12v3M3 16h6v5H3zM15 16h6v5h-6z',
 home:'M3 3h7v7H3zM14 3h7v7h-7zM3 14h7v7H3zM14 14h7v7h-7z',
 calendar:'M5 5h14q2 0 2 2v12q0 2-2 2H5q-2 0-2-2V7q0-2 2-2M7 3v4m10-4v4M3 10h18M8 14h.5M12 14h.5M16 14h.5M8 17.5h.5m3.5 0h.5',
 folder:'M3 18V6q0-2 2-2h5l2 3h7q2 0 2 2v9q0 2-2 2H5q-2 0-2-2M3 10h18',
 box:'M12 2 3 7v10l9 5 9-5V7zM3 7l9 5 9-5m-9 5v10M7.5 4.5l9 5',
 chat:'M20 15a3 3 0 0 1-3 3H9l-5 3V6q0-3 3-3h10q3 0 3 3zM8 9h8m-8 4h5',
 coin:'M21 12a9 9 0 1 1-18 0 9 9 0 1 1 18 0M15 8.5h-4.5a1.75 1.75 0 0 0 0 3.5h3a1.75 1.75 0 0 1 0 3.5H9M12 6v12',
 gear:'M10 3h4l.7 2.1 2.1 1.2L19 6l2 3.5-1.6 1.7v2l1.6 1.6-2 3.5-2.2-.4-2.1 1.2L14 21h-4l-.7-2L7 17.8l-2 .4-2-3.5 1.5-1.6v-2L3 9.5 5 6l2.1.4 2.2-1.2zM15.3 12a3.3 3.3 0 1 1-6.6 0 3.3 3.3 0 1 1 6.6 0',
 moon:'M21 13a9 9 0 1 1-10-10 8 8 0 0 0 10 10Z',
 sun:'M16 12a4 4 0 1 1-8 0 4 4 0 1 1 8 0M12 2v2m0 16v2M2 12h2m16 0h2M5 5l1.5 1.5m11 11L19 19M5 19l1.5-1.5m11-11L19 5',
 eye:'M2 12q4-7 10-7t10 7q-4 7-10 7T2 12ZM15 12a3 3 0 1 1-6 0 3 3 0 1 1 6 0',
 hidden:'M3 3l18 18M9 5q8-1 13 7l-3 4M5 8l-3 4q5 9 14 6M10 10a3 3 0 0 0 4 4',
 sync:'M20 10a8 8 0 0 0-14-3L4 10m0-6v6h6M4 14a8 8 0 0 0 14 3l2-3m0 6v-6h-6',
 export:'M12 3v12m-5-5 5 5 5-5M4 15v4q0 2 2 2h12q2 0 2-2v-4',
 down:'M6 9l6 6 6-6',right:'M9 6l6 6-6 6',arrow:'M4 12h16m-6-6 6 6-6 6',
 up:'M6 15l6-6 6 6',close:'M6 6l12 12M6 18 18 6',menu:'M3 5h18M3 12h18M3 19h18',
 info:'M21 12a9 9 0 1 1-18 0 9 9 0 1 1 18 0M12 11v5m0-9v.2',
 bars:'M4 20h16M6 16V9m6 7V4m6 12V7',layers:'m2 7 10-5 10 5-10 5zM2 12l10 5 10-5M2 17l10 5 10-5',
 input:'M12 3v13m-5-5 5 5 5-5M4 18v2h16v-2',
 output:'M12 16V3m-5 5 5-5 5 5M4 18v2h16v-2',
 bolt:'M14 2 4 14h7l-1 8 10-12h-7Z',
 filter:'M3 6h9m5 0h4M3 18h4m5 0h9M15 3v6M9 15v6M3 12h2m5 0h11M7 9v6',
 search:'M17 10.5a6.5 6.5 0 1 1-13 0 6.5 6.5 0 1 1 13 0M15.5 15.5 21 21',
 table:'M3 4h18v16H3zM3 10h18M3 15h18M10 10v10',
 db:'M4 6a8 3 0 1 0 16 0 8 3 0 1 0-16 0M4 6v12a8 3 0 1 0 16 0V6M4 12a8 3 0 1 0 16 0',
 copy:'M9 9h11v12H9zM5 16H4V3h11v2',
 clock:'M21 12a9 9 0 1 1-18 0 9 9 0 1 1 18 0M12 7v5l3 2',
 gauge:'M3 18a10 10 0 1 1 18 0M7 13l1 1m8-1 2-2m-6 6 4-4M12 7v2',
 trend:'M3 17l6-6 4 4 8-10m-6 0h6v6',
}
const icon=(k,w=18)=>`<svg class="i" width="${w}" height="${w}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.85" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="${paths[k]}"/></svg>`
const pages={overview:['用量总览','home'],live:['实时用量','clock'],calendar:['活跃日历','calendar'],report:['用量报告','report'],trace:['用量追踪','trend'],singles:['单次用量','singles'],chats:['对话分析','threads'],sessions:['会话明细','chat'],projects:['项目分析','folder'],models:['模型分析','box'],cost:['额度与费用','coin'],settings:['设置与数据','gear']}
const colors=['#555bea','#17b79c','#f49a45','#8a61d9','#388be5','#e85b83']
const metrics={total:'总 Token',input:'输入 Token',output:'输出 Token',hit:'缓存命中率',net:'去缓存用量',cache:'缓存输入',fresh:'未缓存输入',reason:'推理输出',count:'用量记录',active:'活跃会话',peak:'单次峰值',avg:'平均每次',cost:'估算费用'}
const kinds=['主会话','子代理','自动审核']
const defaultFilters=()=>({range:'30',from:'',to:'',project:'',model:'',kind:'',archive:''})
let data,prefs,status,a,filters=defaultFilters(),page='overview',metric='total',step='auto',compare=false
let sortKey='total',direction=-1,query='',listPage=0,chartPoints=[],previousPoints=[],calendarMonth=iso().slice(0,7)
let tipTimer,lastFetch=0,lastPoll=0,polling=false,shownDay=iso(),detailId=0,detailParams='',forceNext=false,compositionTarget=null
let splitMode='roles',rankBy='total',lastAnalysis='',openChat=null,chatPage=0,chatRole='',recentMode='chats'
let actualStep='day',traceFocus=null,traceBase='',traceType='projects',traceMetric='total',traceSort='impact'
let traceResult,inspection=null,inspectPage=0,eventOrder='latest',traceIndex=0,traceTimeline=[]
let liveWindow='',liveSnapshot=null,liveType='chats',liveSort='end',liveMeasure='total',timerBusy=false
let timers=[],timerRevision=0,liveRevision=0,finishing=false
let rollingRef='',picker=null,pair=null
let orbPending=false,orbRevision=0
let restarting=false,saving=0
const refreshOptions=[[5,'5 秒'],[15,'15 秒'],[30,'30 秒'],[60,'1 分钟'],[300,'5 分钟'],[0,'仅手动']]
const selectedTimer=()=>timers.find(t=>String(t[0])===liveWindow)
const focusRef=()=>selectedTimer()?selectedTimer()[2]||'':rollingRef
function focusName(ref){
  if(!ref)return '全部对话'
  const c=data.byRef.get(ref)
  if(!c)return '未找到已锁定的对话'
  return groupName({key:c.id},'chats')+(c.title?' · '+c.key.slice(-8):'')
}
const liveKey=source=>[liveWindow,selectedTimer()?.[1],source.version,source.private].join('/')
const activeFilters=()=>page==='trace'?{...filters,...traceFocus,compareFrom:traceBase}:
  page==='live'?{...filters,chatRef:focusRef()}:page==='report'?reports.filters(filters):filters
const detailScope=()=>inspection?.scope||a
const roleColors=[colors[0],colors[1],colors[2]]
const listNames={chats:'对话',projects:'项目',models:'模型',sessions:'会话'}
const basisForList=()=>page==='live'?liveMeasure:rankBy
const newTotals=()=>basisForList()==='net'?'去缓存用量':'总 Token'
const dialog=$('#modal')
const auth=location.hash.slice(1)
if(/^[\w-]{43}$/.test(auth)){
  sessionStorage.setItem('meter',auth)
  history.replaceState({},'',location.pathname)
}
const token=sessionStorage.getItem('meter')||''
let panelLink=null,nextLink=0
async function keepPanelOpen(){
  if(!token||panelLink||performance.now()<nextLink)return
  const link=panelLink=new AbortController()
  try{
    const response=await fetch('/api/panel',{headers:{'X-Meter':token},signal:link.signal})
    if(!response.ok||!response.body)return
    const reader=response.body.getReader()
    // Only socket lifetime matters. Drain each tiny heartbeat without retaining it.
    while(!(await reader.read()).done){}
  }catch{/* Normal polling will reconnect after a service handoff or network interruption. */}
  finally{
    if(panelLink===link){panelLink=null;nextLink=performance.now()+10000}
  }
}
const route=()=>Object.hasOwn(pages,location.hash.slice(1))?location.hash.slice(1):'overview'
page=route()
const whole=n=>Math.round(n||0).toLocaleString('en-US')
const fmt=(n,d=2)=>Number(n||0).toLocaleString('en-US',{maximumFractionDigits:d})
const percent=n=>fmt(n,1)+'%'
const share=n=>n>0&&n<.01?'&lt;0.01%':n>99.99&&n<100?'&gt;99.99%':fmt(n,2)+'%'
const pendingChats=()=>Boolean(data?.metrics.pending&&(status?.busy||data.version!==status?.version))
function num(n,short=false){
  if(!short&&prefs?.unit==='full')return whole(n)
  const units=prefs?.unit==='cn'?[[1e12,'万亿'],[1e8,'亿'],[1e4,'万']]:[[1e12,'T'],[1e9,'B'],[1e6,'M'],[1e3,'K']]
  for(const [v,u] of units)if(n>=v)return fmt(n/v,short?1:2)+u
  return whole(n)
}
const money=n=>n>0&&n<.01?'<$0.01':'$'+n.toLocaleString('en-US',{minimumFractionDigits:2,maximumFractionDigits:2})
const value=(g,k,short=false)=>k==='hit'?percent(g[k]):k==='cost'?(g.priced?money(g.cost)+(g.priced<g.total?' *':''):'未定价'):num(g[k],short)
const exact=(g,k)=>k==='hit'?fmt(g.hit,3)+'%':k==='cost'?value(g,k):whole(g[k])
const label=(g,k,short=false)=>`<span class="number" title="${html(exact(g,k))}">${html(value(g,k,short))}</span>`
const when=(ms,full=false)=>{if(!ms||!isFinite(ms))return '—';const d=new Date(ms);return (full?iso(d):iso(d).slice(5).replace('-','/'))+' '+pad(d.getHours())+':'+pad(d.getMinutes())+(full?':'+pad(d.getSeconds()):'')}
const pc=(x,y)=>y?x/y*100:0
const dateText=k=>k.slice(5).replace('-','/')
const track=(width,tone='var(--accent)')=>`<span class="track"><i style="width:${Math.min(100,Math.max(0,width))}%;background:${tone}"></i></span>`
const selected=(item,current)=>String(item)===String(current)?' selected':''
const opt=(key,name,current)=>`<option value="${html(key)}"${selected(key,current)}>${html(name)}</option>`
const select=(id,name,items,current,extra='')=>`<label class="select ${extra}"><select id="${id}" aria-label="${name}">${items.map(([k,v])=>opt(k,v,current)).join('')}</select>${icon('down',14)}</label>`
const action=(id,name,symbol='',cls='',key='')=>`<button data-action="${id}" data-key="${html(key)}" class="${cls}">${symbol?icon(symbol,16):''}${name}</button>`
function toast(s){
  const t=$('#toast');t.textContent=s;t.hidden=false
  clearTimeout(tipTimer);tipTimer=setTimeout(()=>{t.hidden=true},3500)
}
async function api(endpoint,body,timeout=20000){
  const res=await fetch('/api/'+endpoint,{method:body?'POST':'GET',headers:{'X-Meter':token,...body?{'Content-Type':'application/json'}:{}},body:body?JSON.stringify(body):undefined,signal:AbortSignal.timeout(timeout)})
  if(!res.ok)throw Error((await res.json()).error||'无法读取本机用量')
  return res.json()
}
function applyTheme(){
  const theme=prefs?.theme||'light'
  const dark=theme==='dark'||theme==='system'&&matchMedia('(prefers-color-scheme:dark)').matches
  document.documentElement.dataset.theme=dark?'dark':'light'
  $('[data-action=theme]').innerHTML=icon(dark?'sun':'moon',19)
  $('[data-action=privacy]').innerHTML=icon(prefs?.private?'hidden':'eye')
  $('[data-action=privacy]').classList.toggle('active',!!prefs?.private)
}
function nav(){
  $('#nav').innerHTML=Object.entries(pages).slice(0,-1).map(([k,[name,symbol]],i)=>`${i===0?'<small>数据概览</small>':k==='trace'?'<small>用量分析</small>':k==='cost'?'<small>管理</small>':''}<a href="#${k}" ${page===k?'aria-current="page"':''}>${icon(symbol,19)}${name}${k==='live'&&activeTimer(timers)?'<span class="timer-flag">计量中</span>':''}</a>`).join('')
  $('[data-action=settings]').innerHTML=icon('gear',19)+'设置与数据'
  $('[data-action=settings]').classList.toggle('active',page==='settings')
  $('#heading').textContent=pages[page][0]
  if(!orbPending)document.title=pages[page][0]+' · Codex Meter'
  $('[data-action=export]').hidden=page==='settings'||page==='report'
}
function init(){
  nav()
  $('.foot [data-action=restart]').innerHTML=icon('restart',18)
  $('[data-action=sync]').innerHTML=icon('sync')
  $('[data-action=menu]').innerHTML=icon('menu',21)
  $('[data-action=export]').innerHTML=icon('export',16)+'导出<span>数据</span>'
  applyTheme()
}
function renderOrb(){
  const active=!!status?.orb?.active
  const label=active?'关闭悬浮球':'缩小为悬浮球'
  for(const button of document.querySelectorAll('[data-action=orb]')){
    button.hidden=!status?.orb?.available
    button.disabled=orbPending
    button.classList.toggle('active',active)
    if(button.getAttribute('aria-label')!==label||!button.firstChild){
      button.title=label
      button.setAttribute('aria-label',label)
      button.innerHTML=icon('orb')+'<span>'+(button.closest('.actions')?'悬浮球':label)+'</span>'
    }
  }
}
async function toggleOrb(){
  if(orbPending||!status?.orb?.available)return
  const action=status.orb.active?'close':'open'
  const marker=Array.from(crypto.getRandomValues(new Uint8Array(16)),b=>b.toString(16).padStart(2,'0')).join('')
  orbPending=true
  renderOrb()
  // The native window will only minimize the foreground app with this exact title.
  if(action==='open')document.title='Codex Meter ['+marker+']'
  try{
    const result=await api('orb',{action,marker})
    status.orb=result
    orbRevision++
    if(action==='open'&&result.minimized===false)
      toast('悬浮球已开启，可手动最小化当前窗口')
    if(action==='close')toast('已关闭悬浮球')
  }finally{
    orbPending=false
    document.title=pages[page][0]+' · Codex Meter'
    renderOrb()
  }
}
function renderStatus(){
  if(!status)return
  renderOrb()
  const s=status
  const warn=s.error||s.failed||data?.errors.length
  const busy=s.busy&&(!s.updated||s.total-s.done>1||s.seconds>0.9||s.linking)
  $('#status').innerHTML=`<i class="dot ${warn?'warn':busy||s.queued?'busy':''}"></i>${s.queued?'刷新已排队':busy?'索引中 '+whole(s.done)+' / '+whole(s.total):s.updated?'检查于 '+when(s.updated,true).slice(11):'正在检查日志'}`
  $('[data-action=sync]').classList.toggle('spin',s.busy||s.queued)
  $('#banner').innerHTML=warn?`<div class="notice">${icon('info',16)} ${html(s.error||'部分日志未能读取，统计可能不完整。')} ${action('settings','查看数据源','','link')}</div>`:busy&&s.total>0?`<div class="notice cool">正在读取本机日志，当前显示已完成的部分。${track(pc(s.done,s.total))}</div>`:''
  if(s.linking&&!warn){
    $('#status').innerHTML='<i class="dot busy"></i>正在关联会话'
    $('#banner').innerHTML=`<div class="notice cool">${icon('threads',16)} 正在关联已有会话，剩余 ${whole(s.linking)} 份。完成后将自动更新对话分析。</div>`
  }
}
function disconnected(err){
  $('#status').innerHTML='<i class="dot warn"></i>已断开'
  $('#banner').innerHTML=`<div class="notice">${html(err.message.includes('重新打开')?err.message:'连接中断，当前数据可能已过期。请重新打开 Codex Meter 或重试。')} ${action('retry','重试','','link')}</div>`
}
function reconnect(){
  restarting=true
  sessionStorage.setItem('meter-restarted','1')
  location.reload()
}
async function restartApp(){
  if(restarting)return
  if(saving||orbPending||timerBusy)throw Error('请等当前操作完成后再重启。')
  const instance=status?.instance
  if(!instance)throw Error('还未连上本地服务，请稍后重试。')
  restarting=true
  const msg=dialog.querySelector('.restart-message')
  msg.className='restart-message restart-progress spin'
  msg.innerHTML=icon('sync',18)+'正在重启，等待本地服务就绪…'
  for(const button of dialog.querySelectorAll('button'))button.disabled=true
  try{
    await api('restart',{instance},5000)
    const until=Date.now()+20000
    while(Date.now()<until){
      await new Promise(resolve=>setTimeout(resolve,300))
      const next=await api('status',null,2500).catch(()=>null)
      if(next?.instance&&next.instance!==instance&&!next.restarting){
        reconnect()
        return
      }
    }
    throw Error('暂时没有连上新服务。请稍后重试，或重新打开 Codex Meter。')
  }catch(err){
    restarting=false
    msg.className='restart-message'
    msg.textContent='暂时无法确认重启结果。'
    for(const button of dialog.querySelectorAll('button'))button.disabled=false
    throw Error(err.name==='TimeoutError'||err.name==='TypeError'?'无法连接本地服务，请重新打开 Codex Meter。':err.message)
  }
}
async function poll(force=false){
  if(restarting)return
  if(polling){forceNext=forceNext||force;return}
  polling=true
  lastPoll=Date.now()
  try{
    const last=prefs,rev=timerRevision,previous=status,orbRev=orbRevision
    const incoming=await api('status')
    if(restarting)return
    if(last&&previous?.instance&&incoming.instance!==previous.instance){
      // A restart from the orb or another window must not discard an open editor.
      if(!dialog.open&&!editingSearch()&&!saving&&!timerBusy&&!orbPending)reconnect()
      return
    }
    if(incoming.restarting)return
    keepPanelOpen()
    if(orbRev!==orbRevision)incoming.orb=status.orb
    status=incoming
    if(rev!==timerRevision||timerBusy)return
    const privacyChanged=data&&status.prefs.private!==data.private
    prefs=status.prefs
    const prefsChanged=!!last&&JSON.stringify(last)!==JSON.stringify(prefs)
    if(!last||prefsChanged)applyTheme()
    // The settings page refreshes diagnostics in place when the index changes.
    // Keep its shared interval in sync even when the orb also started a scan.
    const interval=$('#refresh')
    if(interval&&!saving&&interval.value!==String(prefs.refresh))interval.value=String(prefs.refresh)
    if(privacyChanged&&dialog.open)dialog.close()
    if(privacyChanged)clearPrivateViews()
    const canRefresh=!editingSearch()&&!dialog.open&&document.visibilityState==='visible'
    const reportChanged=page==='report'&&(reports.period?.cut&&reports.period.cut!==status.updated||
      previous?.busy&&!status.busy||previous?.error!==status.error)
    const timersChanged=JSON.stringify(timers)!==JSON.stringify(status.timers||[])
    const previousLatest=timers[0]?.[0],previousRunning=activeTimer(timers)
    const watchingHistory=!!selectedTimer()?.[1]
    if(canRefresh||!data||privacyChanged)timers=status.timers||[]
    // A floating orb can change the shared timer while this window is minimized.
    if(page==='live'&&canRefresh&&data&&timersChanged&&!watchingHistory&&timers.length){
      if(timers[0][0]!==previousLatest){
        liveWindow=String(timers[0][0]);liveSnapshot=null;listPage=0
      }
      if(previousRunning!==activeTimer(timers)||timers[0][0]!==previousLatest)
        finishing=!!selectedTimer()?.[1]
    }
    if(!liveWindow||(!selectedTimer()&&!windows.some(([k])=>k===liveWindow))){
      liveWindow=String(activeTimer(timers)||'m60')
    }
    let newer=null,windowChanged=false
    if(force||!data||privacyChanged||canRefresh&&(shownDay!==iso()||data.version!==status.version&&(!status.busy||Date.now()-lastFetch>3200))){
      newer=decode(await api('data'))
      if(newer.private!==prefs.private){forceNext=true;return}
    }
    // Render metadata and exact activity rows from the same index revision.
    // A dialog continues to use the snapshot it opened with.
    if(page==='live'&&(canRefresh||!data||privacyChanged)){
      const src=newer||data,key=liveKey(src)
      const rolling=!selectedTimer()?.[1]
      const pending=!!(finishing&&selectedTimer()?.[1]&&(status.busy||status.queued))
      if(key!==liveSnapshot?.key||force||pending!==finishing||
         rolling&&Date.now()-liveSnapshot.fetched>=4500){
        const raw=await api('live?'+new URLSearchParams({window:liveWindow,version:src.version}))
        if(page==='live'&&key===liveKey(src)&&rev===timerRevision){
          const result=raw.changed?null:decodeActivity(raw,src)
          if(!result){renderStatus();return}
          if(dialog.open&&!privacyChanged)return
          liveSnapshot={...result,key,fetched:Date.now()}
          liveRevision++;windowChanged=true;finishing=pending
        }
      }
    }
    if(rev!==timerRevision||data&&!privacyChanged&&(dialog.open||editingSearch()))return
    if(newer){
      data=newer;shownDay=iso();lastFetch=Date.now()
      lastAnalysis=''
      if(filters.project&&!data.projects.some(p=>p.name===filters.project))filters.project=''
      if(filters.model&&!data.models.includes(filters.model))filters.model=''
      if(page!=='settings'||force||!a||privacyChanged)render(true)
      else updateDiagnostics()
    }else if((prefsChanged||timersChanged||windowChanged||reportChanged)&&canRefresh)render(true)
    renderStatus()
    if(!previous){
      const done=sessionStorage.getItem('meter-restarted')
      sessionStorage.removeItem('meter-restarted')
      if(incoming.restartError)toast(incoming.restartError)
      else if(done)toast(activeTimer(timers)?'重启完成，任务仍在计量':'重启完成')
    }
  }catch(err){disconnected(err)}
  finally{polling=false;if(forceNext){forceNext=false;poll(true)}}
}
function clearPrivateViews(){
  reports.reset()
  ranking.reset()
  filters.project='';query='';traceResult=null;inspection=null;liveSnapshot=null
  $('#view').replaceChildren();$('#filters').replaceChildren();hideTip()
}
async function save(change){
  saving++
  try{prefs=await api('settings',change)}
  finally{saving--}
  applyTheme()
  if(prefs.private!==data.private){
    clearPrivateViews()
    await poll(true)
  }else render()
}
function filterBar(){
  if(page==='settings'){$('#filters').innerHTML='';return}
  const ranges=[['today','今天'],['yesterday','昨天'],['7','近 7 天'],['30','近 30 天'],['month','本月'],['all','全部']]
  const more=Number(filters.kind!=='')+Number(filters.archive!=='')
  const range=activeFilters().range
  const txt=a.hour!==null?dateText(a.from)+' '+pad(a.hour)+':00':a.length===1?a.from:range==='custom'?a.from+' 至 '+a.to:dateText(a.from)+' – '+dateText(a.to)
  $('#filters').innerHTML=`<div class="toolbar">
    ${page==='report'?reports.controls():page==='live'?liveRanges(liveWindow,timers,{action,select,focusName}):
      `<div class="ranges">${ranges.map(([key,name])=>action('period',name,'',range===key?'on':'',key)).join('')}</div>`+
      action('dates',html(txt),'calendar','datebtn '+(range==='custom'?'active':''))}
    <div class="spacer"></div>
    ${action('project-filter','<span>'+html(filters.project?data.projects.find(p=>p.name===filters.project)?.label:'全部项目')+'</span>'+icon('down',14),'folder','project-select '+(filters.project?'active':''))}
    ${select('model-filter','模型筛选',[['','全部模型'],...data.models.map(m=>[m,m])],filters.model,filters.model?'active':'')}
    <button class="icon ${more?'active':''}" data-action="other" title="筛选会话类型与归档状态" aria-label="更多筛选">${icon('filter')}${more||''}</button>
    </div>${filters.project||filters.model||more?`<div class="chips">${[filters.project,filters.model,filters.kind!==''?kinds[+filters.kind]:'',filters.archive!==''?(+filters.archive?'仅归档':'未归档'):''].filter(Boolean).map(s=>'<span>'+html(s)+'</span>').join('')}${action('clear','清除筛选','close','link')}</div>`:''}`
}
function render(preserve=false){
  if(!data)return
  const active=document.activeElement
  const old=(active?.id==='search')?[active.selectionStart,active.selectionEnd]:null
  const scroll=preserve?Array.from(document.querySelectorAll('#view .scroll'),el=>el.scrollLeft):[]
  const focus=preserve&&active?.id?active.id:null
  $('#tip').hidden=true
  if(page==='live'&&liveSnapshot?.key!==liveKey(data)){
    nav()
    $('[data-action=export]').disabled=true
    $('#filters').replaceChildren()
    $('#view').innerHTML='<div class="panel empty" role="status">正在读取这个时段的用量…</div>'
    return
  }
  if(page==='report')reports.prepare(data,status)
  const signature=JSON.stringify([activeFilters(),prefs.rates,iso(),page==='live'?liveRevision:null])
  if(lastAnalysis!==signature){
    a=page==='live'?liveReport(liveSnapshot,data,activeFilters(),prefs):analyze(data,activeFilters(),prefs)
    lastAnalysis=signature
  }
  nav();filterBar();limitRail()
  if(page==='singles'){
    const button=$('[data-action=export]')
    button.disabled=true
    return ranking.mount($('#view'),data,a,filters).then(()=>{
      if(page==='singles')button.disabled=!ranking.snapshot
    })
  }
  if(page==='report'){
    reports.mount($('#view'),data,a,filters,prefs,status)
    if(focus)document.getElementById(focus)?.focus({preventScroll:true})
    return
  }
  const pending=(page==='chats'||page==='trace'&&traceType==='chats')&&pendingChats()
  $('[data-action=export]').disabled=pending||page==='live'&&(!a.total.count||finishing)
  $('#view').innerHTML=pending?`<div class="panel empty">${icon('threads',30)}<h2>正在关联主对话和子会话</h2><p>完成后自动显示汇总。你可以先查看原始会话明细。</p><a class="link" href="#sessions">查看会话明细 ${icon('right',14)}</a></div>`:
    page==='live'?livePanel():page==='settings'?settings():page==='cost'?costView():page==='trace'&&data.rows.length?tracking():!a.rows.length?empty():page==='overview'?overview():page==='calendar'?calendar():analysis()
  if(page==='settings')renderOrb()
  if(old&&$('#search')){$('#search').focus({preventScroll:true});$('#search').setSelectionRange(...old)}
  else if(focus)document.getElementById(focus)?.focus({preventScroll:true})
  if(scroll.length)document.querySelectorAll('#view .scroll').forEach((el,i)=>el.scrollLeft=scroll[i]||0)
}
function livePanel(){
  const pending=pendingChats(),type=pending&&liveType==='chats'?'sessions':liveType
  listPage=Math.min(listPage,Math.max(0,Math.ceil(a[type].length/livePageSize)-1))
  return liveView(a,{timers,selected:liveWindow,issue:status.timerIssue,measure:liveMeasure,
    prefs,sort:liveSort,type,page:listPage,pending,finishing,step:liveSnapshot.step},
    {icon,select,action,tabs,label,num,whole,table,pager,html,refreshOptions,focusName})
}
function switchLive(key){
  liveWindow=String(key);liveSnapshot=null;listPage=0
  render();poll(polling)
}
async function changeTimer(action,ref=''){
  if(timerBusy)return
  timerBusy=true
  let openingLive=false
  try{
    const result=await api('timer',{action,running:activeTimer(timers),ref,
      start:selectedTimer()?.[0],prior:focusRef()})
    timers=result.timers
    liveWindow=String(result.record[0])
    if(action!=='focus')finishing=action==='stop'
    if(action==='start')rollingRef=''
    if(dialog.open)dialog.close()
    listPage=0
    openingLive=page!=='live'&&action==='start'
    if(openingLive)navigate('live')
  }catch(err){
    if(dialog.open)dialog.close()
    throw err
  }finally{
    timerBusy=false;timerRevision++
    if(page==='live')render()
    // The live route already fetches the new timer. A second forced refresh
    // here used to replace the stop button immediately after it appeared.
    if(!openingLive)poll(polling)
  }
}
function chooseFocus(){
  if(!liveSnapshot||pendingChats())return
  picker={items:candidates(data,liveSnapshot,focusName),limit:40}
  modal('锁定对话',`<p class="note">${selectedTimer()?'锁定后会更新这次计量的全部时段，回看时保留选择。':'可以先锁定已有对话，再开始计量。'}包含已关联的子代理和自动审核。列表按最近活动排序，显示时段内筛选前的用量。</p>
    <label class="search">${icon('search')}<input type="search" id="focus-query" autocomplete="off" autofocus
      placeholder="搜索对话、项目或对话 ID" aria-label="搜索对话"></label><div id="choices"></div>`,'focus-picker')
  $('#focus-query').oninput=()=>{picker.limit=40;showCandidates()}
  showCandidates()
}
function showCandidates(){
  $('#choices').innerHTML=pickList(picker.items,$('#focus-query').value,focusRef(),picker.limit,{action,html,num,when})
}
async function setFocus(key){
  const ref=key?data.chats[key]?.ref:''
  if(key&&!ref)throw Error('对话已更新，请刷新后重新选择。')
  if(selectedTimer())return changeTimer('focus',ref)
  rollingRef=ref
  if(dialog.open)dialog.close()
  listPage=0;render()
}
function pairFilters(){
  return [filters.project,filters.model,filters.kind!==''?kinds[+filters.kind]:'',
    filters.archive!==''?(+filters.archive?'仅归档':'未归档'):''].filter(Boolean).join(' · ')||'无附加筛选'
}
async function compareTimers(){
  const ended=timers.filter(r=>r[1])
  if(ended.length<2)return
  const first=selectedTimer()?.[1]?selectedTimer():ended[0]
  pair={ids:[first[0],ended.find(r=>r!==first)[0]],metric:liveMeasure,cache:new Map(),seq:0}
  modal('计量对比','<div id="pair-select"></div><div id="pair-output" aria-live="polite"></div>','pair-dialog')
  await loadPair()
}
async function loadPair(){
  const p=pair,seq=++p.seq
  p.model=null
  const fields=p.ids.map((id,i)=>{
    const current=timers.find(t=>t[0]===id)
    const title=current?.[2]?focusName(current[2]):''
    return `<div><b>${i?'对照':'本次'}</b>
      ${select('pair-'+i,i?'选择对照计量':'选择本次计量',pairOptions(timers,p.ids[1-i],focusName),id)}
      ${title?`<small title="${html(title)}">${html(title)}</small>`:''}</div>`
  })
  $('#pair-select').innerHTML=`<div class="pair-selection">${fields[0]}${action('pair-swap','互换','sync','bare')}${fields[1]}</div>
    <p class="note">两次计量沿用各自锁定的对话 · ${html(pairFilters())}</p>`
  const output=$('#pair-output')
  output.innerHTML='<p class="note">正在核对两段计量…</p>'
  try{
    const reports=await Promise.all(p.ids.map(async id=>{
      if(p.cache.has(id))return p.cache.get(id)
      const [,end,chatRef='']=timers.find(t=>t[0]===id)
      const raw=await api('live?'+new URLSearchParams({window:id,version:data.version}))
      if(pair!==p||p.seq!==seq)return
      const snapshot=!raw.changed&&raw.start===id&&raw.end===end&&raw.focus===chatRef&&decodeActivity(raw,data)
      if(!snapshot)throw Error('计量数据有变化')
      const report=liveReport(snapshot,data,{...filters,chatRef},prefs)
      report.name=focusName(chatRef)
      p.cache.set(id,report)
      return report
    }))
    if(pair!==p||p.seq!==seq||!output.isConnected)return
    p.model=comparison(...reports,p.metric)
    output.innerHTML=comparisonView(p.model,{whole,fmt,html,tabs,action})
  }catch(err){
    if(pair===p&&p.seq===seq)output.innerHTML=`<div class="notice">${html(err.message)}，请刷新后再试。${action('reload-detail','刷新数据','sync','link')}</div>`
  }
}
function openLiveGroup(type,key){
  const f={...activeFilters()}
  let name='分时用量',snapshot=liveSnapshot
  if(type==='project')name=f.project=data.projects[key].name
  else if(type==='model')name=f.model=data.models[key]
  else snapshot=sliceOf(a,key)
  const scope=liveReport(snapshot,data,f,prefs)
  inspection={scope,name,side:'实时用量',type:'live',field:liveMeasure}
  inspectSessions()
}
function empty(){
  const logs=data.rows.length
  return `<div class="panel empty">${icon('bars',36)}<h2>${logs?'这个范围没有用量记录':status.busy?'正在建立索引':'还没有可统计的用量'}</h2>
  <p>${logs?'可以清除筛选条件，或切换到全部日期。':status.busy?'读取完成的会话将自动显示。':'请检查本机 Codex 会话目录，或使用 Codex 完成一次对话。'}</p>
  ${logs?action('reset','查看全部用量','','primary'):action('settings','查看数据源','db')}</div>`
}


function pathFor(vals,max,w,h,margin=0){
  const dx=(w-2*margin)/Math.max(1,vals.length-1)
  const y=v=>Number((h-margin-v/Math.max(1,max)*(h-2*margin)).toFixed(2))
  let d='M'+margin+','+y(vals[0])
  for(let i=1;i<vals.length;i++){
    const x=margin+dx*i,prev=y(vals[i-1]),next=y(vals[i])
    d+=` C${x-dx*.6} ${prev} ${x-dx*.4} ${next} ${x} ${next}`
  }
  return d
}
function spark(series,k,tone){
  const vals=series.map(g=>g[k]),d=pathFor(vals,Math.max(...vals),96,32,2)
  return `<svg viewBox="0 0 96 32" preserveAspectRatio="none" class="spark" aria-hidden="true">
    <defs><linearGradient id="grad${k}" x2="0" y2="1"><stop stop-color="${tone}" stop-opacity=".2"/><stop offset="1" stop-color="${tone}" stop-opacity="0"/></linearGradient></defs>
    <path d="${d} L94,32 H2Z" fill="url(#grad${k})"/><path d="${d}" stroke="${tone}" stroke-width="1.8" fill="none" vector-effect="non-scaling-stroke"/></svg>`
}
function kpis(){
  let series=buckets(a,a.length===1?'hour':a.length>90?'week':'day')
  if(a.length===1&&a.to===iso())series=series.slice(0,new Date().getHours()+1)
  const details={total:'输入 '+num(a.total.input,true),net:'未缓存输入 '+num(a.total.fresh,true),output:'推理输出 '+num(a.total.reason,true),hit:'缓存输入 '+num(a.total.cache,true)}
  return `<div class="kpis">${[['total','layers',0],['net','input',4],['output','output',2],['hit','bolt',1]].map(([k,symbol,i])=>{
    const delta=k==='hit'?(a.total[k]-a.prev[k]):pc(a.total[k]-a.prev[k],a.prev[k])
    const hint=filters.range==='all'||a.prior<data.first||!a.prev[k]?'':`<span class="change ${delta<0?'negative':''}">${delta>0?'↗':delta<0?'↘':'–'} ${Math.abs(delta)<.05&&delta!==0?'&lt;0.1':fmt(Math.abs(delta),1)}${k==='hit'?' pp':'%'}</span> <span>${filters.range==='today'?'较昨日全天':'较上期'}</span>`
    const explain=k==='net'?'未缓存输入加输出':k==='hit'?'缓存输入占全部输入的比例':k==='output'?'已包含推理输出':'含缓存输入及输出'
    return `<button class="panel kpi" aria-pressed="${metric===k}" data-action="kpi" data-key="${k}" style="--tone:${colors[i]}" title="${metrics[k]} · ${exact(a.total,k)}&#10;${explain}&#10;${hint?'上期 '+a.prior+' 至 '+shift(a.from,-1)+' · '+exact(a.prev,k)+'&#10;':''}点击查看趋势">
      <div class="k-top"><span>${metrics[k]}</span>${icon(symbol,18)}</div>
      <strong class="${prefs.unit==='full'?'wide':''}">${label(a.total,k)}</strong>
      <div class="k-bottom"><div><small>${details[k]}</small><div>${hint||explain}</div></div>${spark(series,k,k==='total'?'var(--hero-line)':colors[i])}</div>
    </button>`
  }).join('')}</div>`
}
function niceMax(v){
  const base=10**Math.floor(Math.log10(Math.max(1,v)))
  return base*[1,1.2,1.5,1.6,2,2.4,3,4,5,6,8,10].find(n=>n*base>=v)
}
function plot(){
  const actual=step==='auto'?(a.length===1?'hour':a.length>120?'month':a.length>48?'week':'day'):step
  actualStep=actual
  chartPoints=buckets(a,actual)
  if(actual==='hour'&&a.to===iso()){
    const now=iso()+' '+pad(new Date().getHours())+':00'
    chartPoints=chartPoints.filter(g=>g.key<=now)
  }
  const canCompare=!!a.prev.total&&a.prior>=data.first&&actual!=='month'
  previousPoints=canCompare&&compare?buckets(a,actual,true).slice(0,chartPoints.length):[]
  const values=chartPoints.map(g=>g[metric]), old=previousPoints.map(g=>g[metric])
  const max=metric==='hit'?100:niceMax(Math.max(...values,...old))
  const count=values.length
  const caption=g=>actual==='hour'?(a.length>1?g.key.slice(8,10)+'日 ':'')+g.key.slice(11,16):actual==='month'?g.key.slice(2).replace('-','/'):dateText(g.key)
  const tickCount=Math.min(count,innerWidth<610?4:7)
  const ticks=Array.from({length:tickCount},(_,i)=>Math.round(i*(count-1)/Math.max(1,tickCount-1)))
  const pos=i=>count===1?50:i*100/(count-1)
  const d=pathFor(values,max,800,220)
  const axis=n=>metric==='hit'?percent(n):num(n,true)
  const menu=[['auto','自动'],...a.length<=3?[['hour','按小时']]:[],['day','按天'],['week','按周'],['month','按月']]
  const line=(path,color,extra='')=>`<path d="${path}" fill="none" stroke="${color}" vector-effect="non-scaling-stroke" stroke-width="2.5" stroke-linejoin="round" stroke-linecap="round" ${extra}/>`
  const highIndex=values.indexOf(Math.max(...values)),high=chartPoints[highIndex]
  return `<section class="panel trend">
    <div class="panel-head"><h2>用量趋势</h2><div class="tools">
    <button class="icon bare" data-action="trend-table" aria-label="查看趋势数据表" title="查看趋势数据表">${icon('table',16)}</button>
    ${select('metric','趋势指标',Object.entries(metrics).filter(([k])=>!['cost','avg','peak'].includes(k)),metric)}
    ${select('step','时间粒度',menu.map(([k,v])=>[k,k==='auto'?'自动 · '+menu.find(([z])=>z===actual)[1]:v]),step)}</div></div>
    <div class="legend"><span><i></i>${metrics[metric]}</span>${canCompare?`<label title="${a.prior} 至 ${shift(a.from,-1)}"><input type="checkbox" id="compare" ${compare?'checked':''}>对比上期</label>`:''}
    <button class="peak-link" data-action="trace-point" data-key="${highIndex}" title="追踪峰值时段">峰值 ${caption(high)} · ${value(high,metric,true)} ${icon('right',13)}</button></div>
    <div class="chart">
      ${[0,1,2,3,4].map(i=>`<div class="gridline" style="bottom:${25*i}%"><span>${axis(max*i/4)}</span></div>`).join('')}
      <svg class="areas" viewBox="0 0 800 220" preserveAspectRatio="none" aria-hidden="true">
        <defs><linearGradient id="area" x2="0" y2="1"><stop stop-color="var(--accent)" stop-opacity=".24"/><stop offset="1" stop-color="var(--accent)" stop-opacity=".015"/></linearGradient></defs>
        ${old.length?line(pathFor(old,max,800,220),'var(--muted)','stroke-dasharray="4 6"'):''}
        ${count===1?`<rect x="330" width="140" y="${220-values[0]/max*220}" height="${values[0]/max*220}" fill="var(--accent)"/>`:
          `<path d="${d} L800 220 H0Z" fill="url(#area)"/>${line(d,'var(--accent)')}`}
      </svg>
      ${ticks.map(i=>`<span class="tick" style="left:${pos(i)}%">${caption(chartPoints[i])}</span>`).join('')}
      ${count<=32&&count>1?values.map((v,i)=>`<i class="point" style="left:${pos(i)}%;bottom:${pc(v,max)}%"></i>`).join(''):''}
      <div id="marker" hidden><i class="point"></i></div>
      <div id="chart-hit" role="slider" tabindex="0" aria-label="用量趋势，左右键选择时段，回车查看用量来源" aria-valuemin="1" aria-valuemax="${count}" aria-valuenow="1" data-max="${max}"></div>
    </div>
    <div class="trend-foot"><small>点击图中的时段，查看用量来源</small><a href="#trace" class="link">追踪整个区间 ${icon('arrow',14)}</a></div>
  </section>`
}
function tabs(id,options,current){
  return `<div class="mini-tabs">${options.map(([key,name])=>`<button data-action="${id}" data-key="${key}" aria-pressed="${current===key}">${name}</button>`).join('')}</div>`
}
function split(){
  const parts=[['cache',0],['fresh',1],['output',2]]
  const byRole=splitMode==='roles'
  const segments=byRole?a.roles.map((g,i)=>[kinds[i],g[rankBy],i,i]):parts.map(([k,i])=>[metrics[k],a.total[k],i,k])
  const total=byRole?a.total[rankBy]:a.total.total
  let offset=0
  const circles=segments.map(([,amount,i])=>{
    if(!amount)return ''
    const p=pc(amount,total)
    const gap=p===100?0:Math.min(0.55,p*.15)
    const el=`<circle cx="80" cy="80" r="68" pathLength="100" fill="none" stroke="${colors[i]}" stroke-width="17" stroke-dasharray="${p-gap} ${100-p+gap}" stroke-dashoffset="${-offset}"/>`
    offset+=p
    return el
  }).join('')
  return `<section class="panel distribution"><div class="panel-head"><h2>用量构成 <button class="icon bare" data-action="help" title="统计口径" aria-label="查看统计口径">${icon('info',16)}</button></h2>${tabs('split',[['roles','按来源'],['tokens','按类型']],splitMode)}</div>
    <div class="ring-wrap"><div class="ring"><svg viewBox="0 0 160 160" aria-hidden="true"><g transform="rotate(-90 80 80)">${circles}</g></svg>
    <div title="${whole(total)}"><strong>${num(total,true)}</strong><small>${byRole?newTotals():'总 Token'}</small></div></div></div>
    <div class="part-list">${segments.map(([name,amount,i,k])=>`<button data-action="${byRole?'role':'kpi'}" data-key="${k}" title="${name} · ${whole(amount)} · ${byRole?'查看会话':'查看趋势'}" ${byRole&&!a.roles[i].count?'disabled':''}><span><i style="background:${colors[i]}"></i>${name}</span><b>${num(amount,true)}</b><small>${share(pc(amount,total))}</small></button>`).join('')}</div>
  </section>`
}
function rank(type){
  const project=type==='projects', rows=[...a[type]].sort((x,y)=>y[rankBy]-x[rankBy]).slice(0,5)
  return `<section class="panel rank"><div class="panel-head"><h2>${project?'项目排行':'模型用量'}</h2>
    <a class="link" href="#${type}">查看全部 ${icon('right',14)}</a></div>
    <div class="ranklist">${rows.map((g,i)=>{
      const title=project?data.projects[g.key].name:data.models[g.key]
      const name=project?data.projects[g.key].label:title
      return `<button data-action="${project?'project':'model'}" data-key="${g.key}" title="${html(title)} · ${newTotals()} ${whole(g[rankBy])}">
        <span class="rank-title">${project?`<span class="ranknum">${pad(i+1)}</span>`:`<i class="model-dot" style="background:${colors[i]}"></i>`}<span>${html(name)}</span></span>
        ${track(pc(g[rankBy],rows[0][rankBy]),colors[project?0:i])}
        ${label(g,rankBy,true)}<small>${percent(pc(g[rankBy],a.total[rankBy]))}</small></button>`
    }).join('')}</div></section>`
}
function overview(){
  const type=pendingChats()?'sessions':recentMode
  const byChats=type==='chats'
  const recent=byChats?[...a.chats].sort((x,y)=>y[rankBy]-x[rankBy]):[...a.sessions].sort((x,y)=>y.end-x.end)
  return kpis()+`<div class="grid charts">${plot()}${split()}</div>
    <div class="rank-switch"><div><strong>用量排行</strong><small>${pendingChats()?'':whole(a.chats.length)+' 组对话 · '}${whole(a.total.active)} 个会话 · ${whole(a.total.count)} 条记录</small></div>
    ${tabs('rank',[['total','含缓存'],['net','去缓存']],rankBy)}</div>
    <div class="grid ranks">${rank('projects')}${rank('models')}</div>
    <section class="panel recent"><div class="panel-head">${pendingChats()?'<h2>最近会话</h2>':tabs('recent',[['chats','高用量对话'],['sessions','最近会话']],type)}<a href="#${type}" class="link">查看全部 ${icon('right',14)}</a></div>
    ${table(recent.slice(0,6),type,true)}</section>`
}
function plotIndex(hit,event){
  const r=hit.getBoundingClientRect()
  return Math.max(0,Math.min(chartPoints.length-1,Math.round((event.clientX-r.left)/r.width*(chartPoints.length-1))))
}
function plotTip(i,event){
  const hit=$('#chart-hit')
  if(!hit)return
  const r=hit.getBoundingClientRect(),n=chartPoints.length
  if(event)i=plotIndex(hit,event)
  i=Math.max(0,Math.min(n-1,i))
  const g=chartPoints[i],p=previousPoints[i]
  const marker=$('#marker'),pos=n===1?50:100*i/(n-1)
  marker.hidden=false;marker.style.left=pos+'%'
  marker.firstChild.style.bottom=pc(g[metric],+hit.dataset.max)+'%'
  hit.setAttribute('aria-valuenow',i+1);hit.setAttribute('aria-valuetext',g.key+' '+exact(g,metric))
  const tip=$('#tip')
  tip.innerHTML=`<strong>${g.key}</strong><p>${metrics[metric]} <b>${exact(g,metric)}</b></p>
    ${p?`<p>上期 ${p.key.slice(5)} <b>${exact(p,metric)}</b></p>`:''}
    ${['fresh','cache','output','count'].filter(k=>k!==metric).map(k=>`<p>${metrics[k]} <b>${exact(g,k)}</b></p>`).join('')}`
  tip.hidden=false
  const x=r.left+r.width*pos/100
  tip.style.left=Math.max(6,Math.min(innerWidth-tip.offsetWidth-6,x>innerWidth/2?x-tip.offsetWidth-14:x+14))+'px'
  tip.style.top=Math.max(4,Math.min(innerHeight-tip.offsetHeight-6,r.top+4))+'px'
}


function groupName(g,type){
  if(type==='projects')return data.projects[g.key].label
  if(type==='models')return data.models[g.key]
  if(type==='chats'){
    const chat=data.chats[g.key]
    return chat.title||`${chat.resolved?'对话':'未找到主会话'} · ${chat.key.slice(-8)}`
  }
  return data.sessions[g.key].title
}
function projectsOf(g,full=false){
  return [...g.projects].map(i=>data.projects[i][full?'name':'label']).join(' / ')
}
function roleBar(g,basis=basisForList()){
  const parts=basis==='net'?g.partsNet:g.parts
  const text=parts.map((n,i)=>kinds[i]+' '+whole(n)).join(' · ')
  return `<div class="role-bar" role="img" aria-label="${text}" title="${text}">${parts.map((n,i)=>`<i style="width:${pc(n,g[basis])}%;background:${roleColors[i]}"></i>`).join('')}</div>`
}
function table(rows,type,brief=false){
  const focus=brief&&type==='sessions'&&inspection?inspection.field:page==='live'&&liveSort==='output'?'output':null
  const extra=focus&&!['total','net','hit','active'].includes(focus)?focus:'count'
  const cols=type==='chats'?['total','net','parts',focus==='output'?'output':'active','end']:brief?['total','net',extra,'hit','end']:['total','net','input','cache','output','reason','hit',...type==='sessions'?[]:['active'],'count','peak','avg','cost','end']
  const fields={...metrics,name:listNames[type],end:'最近活动'}
  const mode={projects:'project',models:'model',sessions:'detail',chats:'chat'}[type]
  return `<div class="scroll"><table class="${type}-table"><thead><tr>${['name',...cols].map(k=>{
    if(k==='parts')return `<th><span class="parts-head" title="按${newTotals()}计算">${kinds.map((name,i)=>`<span><i style="background:${roleColors[i]}"></i>${name}</span>`).join('')}</span></th>`
    const sort=!brief&&sortKey===k
    return `<th ${sort?'aria-sort="'+(direction===1?'ascending':'descending')+'"':''}>${brief?fields[k]:action('sort',fields[k]+(sort?icon(direction>0?'up':'down',14):''),'','bare',k)}</th>`
  }).join('')}</tr></thead><tbody>
  ${rows.map(g=>{
    const s=data.sessions[g.key],name=groupName(g,type)
    const sub=type==='projects'?data.projects[g.key].name:type==='chats'?
      (data.chats[g.key].resolved?'':'未找到主会话 · ')+projectsOf(g):type==='sessions'?
      (s.archived?'归档 · ':'')+kinds[s.kind]+' · '+(s.kind?s.key.slice(-8)+' · ':'')+data.projects[s.project].label+' · '+[...g.models].map(mi=>data.models[mi]).join(', '):
      percent(pc(g.total,a.total.total))+' 用量占比'
    return `<tr data-action="${mode}" data-key="${g.key}"><td><button class="row-title" title="${html(name+' · '+sub)}">
      ${icon(pages[type][1],17)}<span><b>${html(name)}</b><small>${html(sub)}</small></span></button></td>
      ${cols.map(k=>`<td${focus===k?' class="focus-metric"':''}${brief&&k===extra?' data-caption="'+fields[k]+'"':''}>${k==='end'?when(g.end):k==='parts'?roleBar(g):label(g,k)}</td>`).join('')}</tr>`
  }).join('')}</tbody></table></div>`
}
function pager(p,n,size,act){
  const count=Math.ceil(n/size)
  if(count<=1)return ''
  return `<div class="pages"><span>共 ${whole(n)} 条</span><button data-action="${act}" data-key="${p-1}" ${p<=0?'disabled':''}>上一页</button><span>${p+1} / ${count}</span><button data-action="${act}" data-key="${p+1}" ${p+1>=count?'disabled':''}>下一页</button></div>`
}
function listRows(type){
  const source=a[type]
  const q=query.toLowerCase().trim()
  return source.filter(g=>{
    if(!q)return true
    const s=data.sessions[g.key]
    const extra=type==='chats'?data.chats[g.key].key+' '+projectsOf(g,true)+' '+[...g.ids].map(i=>data.sessions[i].key).join(' '):
      type==='sessions'?s.key+' '+data.projects[s.project].name+' '+[...g.models].map(i=>data.models[i]).join(' '):type==='projects'?data.projects[g.key].name:''
    return (groupName(g,type)+' '+extra).toLowerCase().includes(q)
  }).sort((g,h)=>direction*(sortKey==='name'?groupName(g,type).localeCompare(groupName(h,type),'zh-CN'):g[sortKey]-h[sortKey]))
}
function strip(groups){
 return `<div class="panel strip">${groups.map(([name,v,note])=>`<div><small>${name}</small><strong>${v}</strong><small>${note}</small></div>`).join('')}</div>`
}
function analysis(){
  const rows=listRows(page),size=20
  const name=listNames[page]
  const {total,roles}=query.trim()?summarize(a.rows,page,rows,data.models,prefs.rates):a
  const best=rows.reduce((best,g)=>!best||g.total>best.total?g:best,null)
  listPage=Math.min(listPage,Math.max(0,Math.ceil(rows.length/size)-1))
  const info=page==='chats'?[['对话组数',whole(rows.length),whole(total.active)+' 个会话'],...roles.map((g,i)=>[kinds[i],label(g,rankBy),whole(g.active)+' 个会话 · '+percent(pc(g[rankBy],total[rankBy]))])]:
    [[name+'数',whole(rows.length),query.trim()?'匹配的'+name:'含用量的'+name],['总 Token',label(total,'total'),'去缓存 '+num(total.net)],
     ['平均每个'+name,rows.length?num(total.total/rows.length):'—','用量记录 '+whole(total.count)],['最高用量占比',best?percent(pc(best.total,total.total)):'—',best?html(groupName(best,page)):'—']]
  return strip(info)+
    `<section class="panel data-table"><div class="panel-head"><h2>${name}列表 <small>${whole(rows.length)}</small></h2>
      ${page==='chats'?tabs('rank',[['total','含缓存'],['net','去缓存']],rankBy):''}
      <label class="search">${icon('search',16)}<input type="search" id="search" value="${html(query)}" aria-label="搜索${name}" placeholder="${page==='chats'?'搜索对话、ID 或项目':page==='sessions'?'搜索会话、ID、项目或模型':'搜索'+name}"></label></div>
    ${rows.length?table(rows.slice(listPage*size,(listPage+1)*size),page)+pager(listPage,rows.length,size,'list-page'):'<div class="empty">没有匹配的记录</div>'}
    <p class="note">${page==='chats'?'按主对话归集，来源比例按'+newTotals()+'计算。点击对话查看每个来源的用量和关联会话。':'点击'+name+'查看'+(page==='sessions'?'每次用量详情':'关联会话')+'。左右滚动可查看更多指标。带 * 的费用仅包含已定价的用量。'}</p></section>`
}
function tracePoint(i){
  if(!chartPoints[i])return
  traceTimeline=chartPoints.map((point,j)=>{
    const scope=chartPeriod(point.key,actualStep,a)
    const aligned=previousPoints[j]?.key.slice(0,10)
    const auto=shift(scope.from,-days(scope.from,scope.to))
    return {scope,base:aligned&&aligned!==auto?aligned:''}
  })
  focusPoint(i)
  traceMetric=traceMetrics.includes(metric)?metric:rankBy
  traceType=pendingChats()?'projects':'chats'
  traceSort='volume'
  hideTip()
  navigate('trace')
}
function focusPoint(i){
  if(!traceTimeline[i])return
  traceIndex=i
  traceFocus=traceTimeline[i].scope
  traceBase=traceTimeline[i].base
  listPage=0
}
function tracking(){
  traceResult=traceReport(a,data,{type:traceType,field:traceMetric,query,sort:traceSort,kinds})
  listPage=Math.min(listPage,Math.max(0,Math.ceil(traceResult.rows.length/tracePageSize)-1))
  return traceView(traceResult,a,{query,page:listPage,sort:traceSort,custom:!!traceBase,
    focused:!!traceFocus,first:data.first,index:traceIndex,count:traceTimeline.length},
    {html,num,fmt,whole,icon,action,select,tabs,pager,metrics})
}
function chooseBaseline(){
  const latest=shift(a.from,-a.length)
  if(latest<data.first){
    modal('选择对比期',`<p>当前区间有 ${a.length} 天，之前的本机历史不足以覆盖同样的天数。最早的记录在 ${data.first}。</p><p class="note">请选择更短的区间，或将本期起点往后移。</p>`)
    return
  }
  const caption=from=>spanLabel(from,shift(from,a.length-1),a.hour)
  form('选择对比期',`<p>本期 · ${traceResult.from}</p>
    <label>对比期起点<input type="date" name="base" value="${a.prior}" min="${data.first}" max="${latest}" required></label>
    <p id="base-range">对比期 · ${caption(a.prior)}</p>
    <p class="note">对比期与本期天数相同，且不重叠。${a.hour!==null?'只对比相同的本地小时。':''}</p>`,
    fd=>{
      const v=fd.get('base')
      if(!v||v<data.first||v>latest)throw Error('请选择有效的起始日期')
      traceBase=v===latest?'':v
      listPage=0;render()
    },'','应用对比')
  dialog.querySelector('[name=base]').oninput=e=>{
    $('#base-range').textContent=e.target.value?'对比期 · '+caption(e.target.value):'请选择起点'
  }
}
function inspect(key,previous){
  const row=traceResult.rows.find(g=>g.key===key)
  if(!row||!(previous?row.oldCount:row.nowCount))return
  const f={...activeFilters(),range:'custom',from:previous?a.prior:a.from,to:previous?a.priorEnd:a.to,compareFrom:''}
  if(traceType==='projects')f.project=data.projects[key].name
  if(traceType==='models')f.model=data.models[key]
  if(traceType==='roles')f.kind=String(key)
  const scope=analyze(data,f,prefs)
  inspection={scope,name:row.name,side:previous?'对比期':'本期',type:traceType,field:traceMetric}
  inspectPage=0
  if(traceType==='chats')chatDetail(key)
  else inspectSessions()
}
function inspectSessions(p=0){
  if(!inspection)return
  const {scope:g,name,side,field}=inspection
  inspectPage=p;openChat=null
  const rows=[...g.sessions].sort((x,y)=>y[field]-x[field]||y.total-x.total)
  modal(side+' · 关联会话',`<div class="detail-meta"><h3>${html(name)}</h3>
      <p>${scopeTime(g)} · ${whole(g.total.active)} 个会话</p></div>
    ${strip([['总 Token',label(g.total,'total',true),whole(g.total.count)+' 条记录'],['去缓存用量',label(g.total,'net',true),'未缓存输入加输出'],
        ['输出 Token',label(g.total,'output',true),'推理 '+num(g.total.reason,true)],['缓存命中率',label(g.total,'hit'),'缓存输入 '+num(g.total.cache,true)]])}
    <div class="panel-head"><h3>按${metrics[field]}排序</h3><small>点击会话查看逐次响应</small></div>
    ${table(rows.slice(p*12,(p+1)*12),'sessions',true)}${pager(p,rows.length,12,'inspect-page')}`,'drawer chat-drawer')
}
const backToSessions=()=>inspection&&inspection.type!=='chats'?action('inspect-back','返回关联会话','bars','link'):''
const scopeTime=g=>g.bounds?interval(g.bounds,true):spanLabel(g.from,g.to,g.hour)
const scopeCaption=g=>(inspection?inspection.side+' · ':'')+scopeTime(g)+' · '+html(g.model||'全部模型')
function heat(value,max){
  return !value?'':`style="--heat:${Math.round(9+89*Math.sqrt(value/max))}%;--ink:${value/max>.39?'#fff':'var(--text)'}"`
}
function calendar(){
  if(calendarMonth<a.from.slice(0,7)||calendarMonth>a.to.slice(0,7))calendarMonth=a.to.slice(0,7)
  const first=calendarMonth+'-01',start=shift(first,-((date(first).getDay()+6)%7))
  const next=iso(new Date(+first.slice(0,4),+first.slice(5,7),1))
  const cells=Math.ceil(days(start,shift(next,-1))/7)*7
  const weekdays=['一','二','三','四','五','六','日']
  const peak=[...a.byDay.values()].sort((x,y)=>y.total-x.total)[0]
  const intensity=Math.max(...[...a.calendar.values()].map(g=>g.total))
  return strip([['活跃天数',a.byDay.size+' 天','共 '+a.length+' 天'],['活跃日均用量',num(a.total.total/a.byDay.size),'总量 '+num(a.total.total)],['高峰日',peak.key,num(peak.total)+' Token'],['活跃会话',whole(a.total.active),whole(a.total.count)+' 条用量记录']])+
    `<section class="panel"><div class="panel-head"><h2>每日用量</h2><div class="tools">
    <button data-action="month" data-key="${shift(first,-1).slice(0,7)}" ${first<=a.from?'disabled':''}>上月</button><b>${calendarMonth}</b>
    <button data-action="month" data-key="${next.slice(0,7)}" ${next>a.to?'disabled':''}>下月</button></div></div>
    <div class="calendar">${weekdays.map(w=>'<small>周'+w+'</small>').join('')}
    ${Array.from({length:cells},(_,i)=>{
      const day=shift(start,i),g=a.byDay.get(day)
      if(day<first||day>=next)return '<div></div>'
      const text=day+' · '+whole(g?.total)+' Token'
      return `<button data-action="day" data-key="${day}" ${!g?'disabled':''} ${heat(g?.total,peak.total)} title="${text}" aria-label="${text}">${+day.slice(-2)}<b>${g?num(g.total,true):''}</b></button>`
    }).join('')}</div><p class="note">点击有用量的日期，查看当天会话。颜色越深，用量越高。</p></section>
    <section class="panel"><div class="panel-head"><h2>每周活跃时段</h2><small>所选日期范围 · 本地时间</small></div>
    <div class="scroll"><div class="heatmap"><span></span>${Array.from({length:24},(_,i)=>'<small>'+pad(i)+'</small>').join('')}
    ${weekdays.map((w,j)=>`<small>周${w}</small>`+Array.from({length:24},(_,i)=>{
      const g=a.calendar.get(j*24+i),t='周'+w+' '+pad(i)+':00 · '+whole(g?.total)+' Token'
      return `<div ${heat(g?.total,intensity)} title="${t}" aria-label="${t}" role="img"></div>`
    }).join('')).join('')}</div></div></section>`
}
function windowName(n){
  if(!n)return '用量窗口'
  return n%1440===0?n/1440+' 天':n%60===0?n/60+' 小时':n+' 分钟'
}
function limitRow([used,minutes,at]){
  const expired=at&&at*1000<=Date.now()
  return `<div class="quota-row"><div><span>${windowName(minutes)}${expired?'快照':'已用'}</span><b>${percent(used)}</b></div>
  ${track(used,expired?'var(--muted)':used>=85?'#ee9146':'var(--accent)')}
  <small>${expired?'重置时间已过':at?when(at*1000)+' 重置':'重置时间未知'}</small></div>`
}
function limitRail(){
  const lim=data.limits.find(l=>l.id==='codex')||data.limits[0]
  const today=iso(),first=today.slice(0,8)+'01'
  const used=a.bounds&&prefs.budget?data.rows.reduce((n,r)=>n+(r.day>=first&&r.day<=today?r.total:0),0):a.month.total
  const ratio=pc(used,prefs.budget)
  const budget=prefs.budget?`<div class="quota-row"><div><span>本月预算</span><b>${percent(ratio)}</b></div>${track(ratio,ratio>=80?'#ee9146':'var(--accent)')}<small>${ratio>=100?'已超出预算':ratio>=80?'即将用完':'剩余 '+num(prefs.budget-used,true)}</small></div>`:''
  $('#limit').innerHTML=lim||budget?`<a class="quota" href="#cost" title="${lim?'日志快照 · '+when(lim.at,true):'本月用量'}"><div><b>${icon('gauge',16)} ${lim?'额度快照':'用量预算'}</b>${icon('right',14)}</div>${lim?lim.windows.slice(0,2).map(limitRow).join(''):''}${budget}</a>`:''
}
function costView(){
  const b=prefs.budget,ratio=pc(a.month.total,b)
  return strip([['估算费用 · USD',html(value(a.total,'cost')),'所选区间 · 仅计已设单价'],['已定价用量',percent(pc(a.total.priced,a.total.total)),whole(a.models.filter(g=>g.priced).length)+' / '+a.models.length+' 个模型'],
    ['去缓存用量',label(a.total,'net'),'未缓存输入 + 输出'],['缓存输入',label(a.total,'cache'),'命中率 '+percent(a.total.hit)]])+
    `<div class="grid ranks"><section class="panel"><div class="panel-head"><h2>额度快照</h2><small>最近一次日志记录</small></div>
    ${data.limits.map(l=>`<div class="limitgroup"><small>${html(l.id)} · ${when(l.at,true)}</small>${l.windows.map(limitRow).join('')}</div>`).join('')||'<p>本机暂未记录额度信息。</p>'}
    <p class="note">快照可能滞后。超过重置时间后，请以新日志为准。</p></section>
    <section class="panel"><div class="panel-head"><h2>本月 Token 预算</h2>${action('budget',b?'修改':'设置预算','','link')}</div>
    <p class="hero-num">${label(a.month,'total')}</p>${track(ratio,ratio>90?'#ef893c':'var(--accent)')}
    <p>${b?percent(ratio)+' · '+(ratio>100?'超出 '+whole(a.month.total-b):'剩余 '+whole(b-a.month.total))+' / '+whole(b):'未设置预算'}</p>
    <p class="note">按本机自然月汇总所有项目和模型，包含缓存。预算只用于提醒，不会中断 Codex。</p></section></div>
    <section class="panel"><div class="panel-head"><h2>模型费用</h2>${action('prices','设置单价','coin')}</div>
    <p class="note">使用自定义的每百万 Token 美元单价。按未缓存输入、缓存输入、输出分别计算。这里只估算等价费用，实际订阅和账单请查看服务商记录。</p>
    <div class="scroll"><table><thead><tr><th>模型</th><th>未缓存输入</th><th>缓存输入</th><th>输出</th><th>估算费用</th></tr></thead><tbody>
    ${a.models.map(g=>`<tr><td>${html(data.models[g.key])}</td>${['fresh','cache','output','cost'].map(k=>'<td>'+label(g,k)+'</td>').join('')}</tr>`).join('')}</tbody></table></div></section>`
}


function diagnostics(){
  const m=data.metrics
  const items=[['日志文件',status.total],['压缩日志',status.packed],['已归档',m.archived],['无用量',m.empty],
    ['对话组数',pendingChats()?null:Object.keys(data.chats).length],['缺少主会话',pendingChats()?null:m.unresolved],
    ['用量明细',m.records],['逐次响应',m.direct],['已配对快照',m.pairs],['重复快照',m.repeat],
    ['跳过继承记录',m.inherited],['重复文件',status.duplicates],['计数重置',m.resets],['上下文快照',m.context],
    ['起始基线调整',m.baseline],['回退读取',m.fallback],['异常计数',m.anomaly],['损坏记录',m.bad],['读取失败',data.errors.length]]
  return `<div class="info-grid">${items.map(([label,v])=>`<div><small>${label}</small><b>${whole(v)}</b></div>`).join('')}</div>
  <p class="note">日志约 ${fmt(status.bytes/1e9)} GB · 当前索引 ${whole(m.indexed)} 份 · 最近检查 ${when(status.updated,true)} · 处理 ${whole(status.changed)} 个文件，耗时 ${fmt(status.seconds)} 秒</p>
  ${data.errors.length?'<details><summary>未能读取的日志</summary>'+data.errors.map(([name,error])=>'<p>'+html(name)+' · '+html(error)+'</p>').join('')+'</details>':''}`
}
function updateDiagnostics(){if($('#diagnostics'))$('#diagnostics').innerHTML=diagnostics()}
function help(){
  return `<div class="help">
  <p><b>对话与来源</b>　同一主对话下的分段日志、子代理和自动审核会合并展示。只使用日志中的关联 ID。找不到主记录时会单独标记，筛选后只统计符合条件的部分。</p>
  <p><b>总 Token</b>　读自日志总量，通常等于输入加输出。输入已经包含缓存输入，输出已经包含推理。缓存命中率是缓存输入占全部输入的比例。</p>
  <p><b>去缓存用量</b>　未缓存输入加输出，适合与 Codex 的简略用量对照。单次使用可能反复带入相同上下文，总量会高于手动输入的文字量。</p>
  <p><b>记录与会话</b>　优先读取逐次响应的 usage。旧格式按累计值差额计算，首条优先采用单次用量。合并配对快照，排除可识别的继承记录与重复计数。一次提问可能包含多次响应。</p>
  <p><b>范围</b>　当日本地时间 00:00 起统计，跨日会话按响应时间分摊。上期取之前相同天数，包含完整自然日。pp 指百分点。默认包含主会话、子代理、自动审核和归档记录。</p>
  <p><b>用量报告</b>　按本地自然日、周一至周日或自然月统计。未结束时，以上次索引时刻对齐上一期。名称默认按本期用量排名编号，图片和 Markdown 都不会列出对话标题和 ID。</p>
  <p><b>实时用量</b>　按日志中的响应时间统计，包含起点，排除终点。结束时会检查新增日志。分时图中每根柱表示该时段的用量，平均速率使用整段时长。</p>
  <p><b>对话计量</b>　默认包含并行对话。锁定后只计算该对话及其已关联的子代理和审核。计量保存起止时间，锁定时另存对话标识的摘要。回看与对比会按当前日志、筛选和价格重新计算。两次的差值为本次减去对照。</p>
  <p><b>统计边界</b>　只覆盖本机保留的日志。缺失、清理、跨设备、日志格式变更或手动复制会影响完整性。模型优先取响应记录，其次取轮次上下文。额度使用日志快照。</p></div>`
}
function settings(){
  const setting=(title,hint,control)=>`<div class="setting"><div><b>${title}</b><small>${hint}</small></div>${control}</div>`
  return `<section class="panel"><div class="panel-head"><h2>显示与刷新</h2></div>
    ${setting('外观','切换浅色、深色或跟随系统',select('theme','外观',[['light','浅色'],['dark','深色'],['system','跟随系统']],prefs.theme))}
    ${setting('数字格式','将鼠标停在数值上可查看完整数字',select('unit','数字格式',[['compact','K / M / B'],['cn','万 / 亿'],['full','完整数字']],prefs.unit))}
    ${setting('自动刷新','增量读取日志，定期核对已有记录',select('refresh','自动刷新',refreshOptions,prefs.refresh))}
    ${setting('重启软件','重新启动本地服务并连接当前面板。保留设置、用量记录和进行中的计量。',action('restart','重启软件','restart'))}
    ${setting('桌面悬浮球',status?.orb?.available?'左键单击圆球或窄条展开小窗，右键选择“返回主界面”。点“精简”缩短小窗，点用量或额度更换球面指标。双环对应 5 小时和 7 天额度，在“额度”页切换已用或剩余。“逐笔”可看最近 5 笔并显示到球面。“走势”可选总用量、去缓存或输出，点“显示用量”或“显示均速”固定到球面。点左下角计量区查看详情，有两段记录就能点“对比”核对每分钟消耗。点左上角检查时间可修改刷新间隔或重读最近 3 份日志。':'请使用包含悬浮球的 Windows 版 EXE。',status?.orb?.available?action('orb',status.orb.active?'关闭悬浮球':'缩小为悬浮球','orb'):'')}
    ${setting('隐私模式','在界面与新导出中隐藏项目路径、会话标题和原始 ID。',action('privacy-setting',prefs.private?'已开启 · 关闭':'开启',prefs.private?'hidden':'eye'))}
    ${setting('费用估算','按模型自定义每百万 Token 的美元单价',action('prices','管理单价','coin'))}
    </section>
    <section class="panel source"><div class="panel-head"><h2>本机数据源</h2>${action('rebuild','重建索引','sync')}</div>
    <code>${html(data.home)}</code><p class="note">只读扫描 sessions 和 archived_sessions 中的 JSONL 与 Zstandard 压缩日志。会话名称来自 session_index.jsonl。程序只在本机提供面板，索引保存在 EXE 旁的 .meter 目录，不保存对话正文。显示时间采用系统本地时区。</p>
    <div id="diagnostics">${diagnostics()}</div></section>
    <section class="panel"><div class="panel-head"><h2>统计口径</h2><small>Codex Meter · v1.19.0</small></div>${help()}</section>`
}
function modal(title,body,cls=''){
  $('#tip').hidden=true
  dialog.className=cls
  dialog.innerHTML=`<div class="modal-head"><h2 id="dialog-title">${html(title)}</h2><button data-action="close" aria-label="关闭" class="icon bare">${icon('close',20)}</button></div>${body}`
  if(!dialog.open)dialog.showModal()
  dialog.scrollTop=0
  dialog.querySelector('[autofocus]')?.focus()
}
function form(title,fields,submit,cls='',caption='确定'){
  modal(title,`<form>${fields}<p id="err" role="alert"></p><div class="form-actions">${action('close','取消')}<button class="primary" type="submit">${caption}</button></div></form>`,cls)
  const f=dialog.querySelector('form')
  f.querySelector('[data-action=close]').type='button'
  f.onsubmit=async e=>{
    e.preventDefault()
    const btn=f.querySelector('[type=submit]')
    btn.disabled=true
    try{
      await submit(new FormData(f))
      if(f.isConnected)dialog.close()
    }catch(err){
      if(f.isConnected){f.querySelector('#err').textContent=err.message;btn.disabled=false}
    }
  }
}
function projectFilter(){
  modal('选择项目',`<label class="search">${icon('search')}<input type="search" id="project-query" autofocus placeholder="搜索项目名称或路径" aria-label="查找项目"></label><div id="choices"></div>`)
  const volumes=new Map()
  for(const r of a.bounds?liveSnapshot.rows:data.rows){
    if(a.bounds&&focusRef()&&a.focus?.id!==r.chat)continue
    if(r.day<a.from||r.day>a.to||(filters.model&&filters.model!==data.models[r.mi])||
       (filters.kind!==''&&r.kind!==+filters.kind)||(filters.archive!==''&&r.archived!==!!+filters.archive))continue
    volumes.set(r.pi,(volumes.get(r.pi)||0)+r[basisForList()])
  }
  const ordered=[...data.projects].sort((p,q)=>(volumes.get(q.i)||0)-(volumes.get(p.i)||0))
  function update(){
    const q=$('#project-query').value.trim().toLowerCase()
    const list=ordered.filter(p=>p.name.toLowerCase().includes(q))
    $('#choices').innerHTML=action('choose','全部项目','','choice','')+
      list.map(p=>action('choose',`<b>${html(p.label)}<span>${volumes.has(p.i)?num(volumes.get(p.i),true):'—'}</span></b><small>${html(p.name)}</small>`,'','choice '+(p.name===filters.project?'on':''),p.i)).join('')
  }
  $('#project-query').oninput=update;update()
}
function prices(){
  const models=[...new Set([...data.models,...Object.keys(prefs.rates)])]
  const names=['未缓存输入','缓存输入','输出']
  form('设置模型单价',`<p class="note">单位为美元 / 百万 Token。每行填满三项，整行留空可取消定价。修改后会按当前单价重新估算所有日期。</p>
  <div class="scroll"><table><thead><tr><th>模型</th>${names.map(s=>'<th>'+s+'</th>').join('')}</tr></thead>
  <tbody>${models.map((m,i)=>`<tr><td>${html(m)}</td>${names.map((n,j)=>`<td><input name="r${i}" type="number" step="any" min="0" max="100000000" placeholder="—" aria-label="${html(m+' '+n)}" value="${prefs.rates[m]?.[j]??''}"></td>`).join('')}</tr>`).join('')}</tbody></table></div>`,
    async fd=>{
      const rates=Object.create(null)
      models.forEach((m,i)=>{
        const row=fd.getAll('r'+i)
        if(!row.some(Boolean))return
        if(!row.every(Boolean))throw Error(m+' 需要三项单价')
        rates[m]=row.map(Number)
      })
      await save({rates});toast('已更新估算单价')
    },'prices','保存单价')
}
function eventRows(events){
  return [['时间','模型','总 Token','去缓存用量','未缓存输入','输入','缓存输入','输出','推理输出','缓存写入','模型上下文窗口'],
    ...events.map(([,ms,m,i,c,o,r,t,w,win])=>[detailScope().bounds?stamp(ms):when(ms,true),m,t,Math.max(0,i-c)+o,Math.max(0,i-c),i,c,o,r,w,win||''])]
}
function chatDetail(gid,role='',p=0){
  const scope=detailScope(),g=scope.byChat.get(gid)
  if(!g){toast('当前筛选下没有这组对话');return}
  const chat=data.chats[gid]
  if(pendingChats())return toast('对话归集完成后即可查看')
  openChat=gid;chatRole=role;chatPage=p
  const sort=inspection?.field||basisForList()
  const basis=sort==='net'?'net':'total'
  const members=[...g.ids].map(fid=>scope.bySession.get(fid)).sort((x,y)=>y[sort]-x[sort])
  const filtered=role===''?members:members.filter(v=>data.sessions[v.key].kind===+role)
  const tabsForGroup=[['','全部'],...kinds.map((k,i)=>[String(i),k]).filter(([k])=>members.some(v=>data.sessions[v.key].kind===+k))]
  modal('对话用量',`<div class="detail-meta">${backToSessions()}<h3>${html(groupName(g,'chats'))}</h3>
    <p>${html(projectsOf(g,true))}</p>
    <code>${html(chat.key)}</code>${prefs.private?'':action('copy-chat','复制 ID','copy','link')}
    ${page==='live'?(focusRef()!==chat.ref?action('focus-set','只看此对话','threads','link',gid):''):
      !activeTimer(timers)&&!status.timerIssue?action('chat-meter','为此对话开始计量','clock','link',gid):''}
    <p>${scopeCaption(scope)} · ${whole(g.active)} 个会话</p>
    ${chat.resolved?'':'<div class="notice">未找到主会话。此处仅汇总能关联的现有记录。</div>'}</div>
    ${strip([['总 Token',label(g,'total',true),'输入 '+num(g.input,true)],['去缓存用量',label(g,'net',true),'未缓存输入 '+num(g.fresh,true)],['输出 Token',label(g,'output',true),'推理 '+num(g.reason,true)],['缓存命中率',label(g,'hit'),'缓存输入 '+num(g.cache,true)]])}
    <section class="chat-parts"><h3>各来源用量</h3>${roleBar(g,basis)}
      <div class="scroll"><table><thead><tr><th>来源</th><th>会话数</th><th>总 Token</th><th>去缓存用量</th><th>${metrics[basis]}占比</th></tr></thead>
      <tbody>${kinds.map((name,i)=>`<tr><td><span class="source-name"><i style="background:${roleColors[i]}"></i>${name}</span></td><td>${members.filter(v=>data.sessions[v.key].kind===i).length}</td>
        <td>${whole(g.parts[i])}</td><td>${whole(g.partsNet[i])}</td><td>${share(pc((basis==='net'?g.partsNet:g.parts)[i],g[basis]))}</td></tr>`).join('')}</tbody></table></div></section>
    <div class="panel-head"><h3>关联会话 · ${filtered.length}</h3>${tabs('chat-role',tabsForGroup,role)}</div>
    ${table(filtered.slice(p*12,p*12+12),'sessions',true)}${pager(p,filtered.length,12,'chat-page')}`,'drawer chat-drawer')
}
const eventOrders=[['latest','时间倒序'],['oldest','时间正序'],['total','总量最高'],['net','去缓存最高'],
  ['fresh','未缓存输入最高'],['input','输入最高'],['cache','缓存输入最高'],['output','输出最高'],['reason','推理最高']]
const eventMismatch=(result,g)=>result.total!==g.count||result.tokens!==g.total
const staleMessage=()=>`<div class="notice">这段用量刚刚有变化，请刷新后重新打开。${action('reload-detail','刷新数据','sync','link')}</div>`
async function detail(fid,p=0,order='latest'){
  const scope=detailScope(),s=data.sessions[fid],g=scope.bySession.get(fid)
  if(!s||!g){toast('记录已更新，请再试一次');return}
  detailId=fid;eventOrder=order
  const params=new URLSearchParams({id:fid,from:scope.from,until:shift(scope.to,1),model:scope.model,page:p,order})
  if(scope.hour!==null)params.set('hour',scope.hour)
  if(scope.bounds){params.set('lo',scope.bounds.start);params.set('hi',scope.bounds.end)}
  detailParams=params.toString()
  modal('会话明细',`<div class="detail-meta">${backToSessions()}${pendingChats()?'':action('parent-chat',openChat===s.chat?'返回对话用量':'查看所属对话','threads','link',s.chat)}<h3>${html(s.title)}</h3><p>${html(data.projects[s.project].name)} · ${kinds[s.kind]} ${s.archived?' · 已归档':''}</p>
    <code>${html(s.key)}</code>${prefs.private?'':action('copy','复制 ID','copy','link')}
    <p>${scopeCaption(scope)}</p></div>
    ${strip([['总 Token',label(g,'total',true),whole(g.count)+' 条记录'],['去缓存用量',label(g,'net',true),'缓存命中 '+percent(g.hit)],['推理输出',label(g,'reason',true),'全部输出 '+num(g.output,true)],['估算费用',html(value(g,'cost')),'美元 · 已定价部分']])}
    <div id="events" class="detail-events">正在读取逐次用量…</div>`,'drawer')
  const el=$('#events')
  try{
    const result=await api('events?'+params)
    if(!el.isConnected||!dialog.open)return
    if(eventMismatch(result,g)){el.innerHTML=staleMessage();return}
    const exportRows=eventRows(result.events)
    el.innerHTML=`<div class="panel-head"><h3>逐次用量 · ${whole(result.total)}</h3><div class="tools">
      ${select('event-order','逐次响应排序',eventOrders,eventOrder)}${action('detail-csv','导出全部明细','export','link')}</div></div>
      ${pager(p,result.total,50,'event-page')}
      <div class="scroll"><table><thead><tr>${exportRows[0].map(k=>'<th>'+k+'</th>').join('')}</tr></thead><tbody>
      ${exportRows.slice(1).map(row=>'<tr>'+row.map(v=>'<td>'+(typeof v==='number'?whole(v):html(v||'—'))+'</td>').join('')+'</tr>').join('')}</tbody></table></div>
      ${pager(p,result.total,50,'event-page')}`
  }catch(err){el.textContent=err.message}
}
function download(rows,format,name,scope=a){
  const payload=format==='csv'?csv(rows):JSON.stringify(rows.slice(1).map(row=>Object.fromEntries(rows[0].map((k,i)=>[k,row[i]]))),null,2)
  const hour=scope.bounds?'_'+scope.bounds.start+'-'+scope.bounds.end:scope.hour===null?'':'_'+pad(scope.hour)+'h'
  saveBlob(new Blob([payload],{type:format==='csv'?'text/csv;charset=utf-8':'application/json'}),
    'codex-'+name+'-'+scope.from+'_'+scope.to+hour+'.'+format)
}
function saveBlob(blob,name){
  const url=URL.createObjectURL(blob)
  const anchor=document.createElement('a')
  anchor.href=url;anchor.download=name
  document.body.append(anchor);anchor.click();anchor.remove()
  setTimeout(()=>URL.revokeObjectURL(url),20000)
}
function exportDialog(){
  if(page==='singles')return ranking.export()
  if(page==='trace'){
    if(!data.rows.length||!traceResult?.rows.length)return toast('当前没有可导出的追踪记录')
    const snapshot=traceResult
    form('导出用量追踪',`<p>${snapshot.from} · ${metrics[snapshot.field]}</p>
      <p class="note">${snapshot.comparable?'对比期 · '+snapshot.prior:'历史不足，仅导出本期。'}</p>
      <label>文件格式${select('format','文件格式',[['csv','CSV · Excel 兼容'],['json','JSON']],'csv')}</label>
      <p class="note">按${traceTypes[snapshot.type]}导出全部 ${whole(snapshot.rows.length)} 条匹配结果，保留当前排序及搜索条件。${prefs.private?'已启用隐私模式。':'分享前请检查名称、路径及对话 ID。'}</p>`,
      ()=>download(traceExport(snapshot,metrics),$('#format').value,'trace-'+snapshot.type),'','导出文件')
    return
  }
  const options=[a.bounds?['timeline','分时用量']:['day','每日用量'],['chats','按对话汇总'],['projects','项目汇总'],['models','模型汇总'],['sessions','会话列表']].filter(([type])=>type!=='chats'||!pendingChats())
  if(!a.total.count)return toast('当前范围没有可导出的数据')
  form('导出用量',`<p id="export-total"></p>
    <label>统计维度${select('dimension','统计维度',options,options.some(([k])=>k===page)?page:options[0][0])}</label>
    <label>文件格式${select('format','文件格式',[['csv','CSV · Excel 兼容'],['json','JSON']],'csv')}</label>
    <p class="note">按当前日期、项目、模型及会话筛选导出。选择当前列表时保留搜索条件。${prefs.private?'已隐藏会话 ID、标题与项目路径。':'项目和会话导出可能包含名称、路径和会话 ID，共享前可开启隐私模式。'}</p>`,()=>{
      const type=$('#dimension').value
      const head={timeline:[],day:['日期'],projects:['项目路径'],models:['模型'],chats:['对话','对话 ID','项目','主会话记录',...kinds.map(s=>s+'总量'),...kinds.map(s=>s+'去缓存量'),'最近活动'],sessions:['会话','ID','项目','类型','归档','模型','最近活动','对话 ID']}[type]
      if(a.bounds)head.unshift('起始时间','结束时间（不含）','计量范围')
      const keys=['total','input','cache','fresh','output','reason','net','hit','active','count','peak']
      const rows=[[...head,...keys.map(k=>metrics[k]+(k==='hit'?' (%)':'')),'缓存写入','估算费用 (USD)','已定价 Token']]
      const list=type==='timeline'?a.series:type==='day'?buckets(a,'day'):type===page?listRows(type):a[type]
      if(!list.length)throw Error('当前搜索没有匹配的记录')
      for(const g of list){
        const s=data.sessions[g.key]
        const first=type==='timeline'?[]:type==='day'?[g.key]:type==='models'?[data.models[g.key]]:type==='projects'?[data.projects[g.key].name]:
         type==='chats'?[groupName(g,type),data.chats[g.key].key,projectsOf(g,true),data.chats[g.key].resolved?'已关联':'未找到',...g.parts,...g.partsNet,when(g.end,true)]:
         [s.title,s.key,data.projects[s.project].name,kinds[s.kind],s.archived?'是':'否',[...g.models].map(i=>data.models[i]).join(' / '),when(g.end,true),pendingChats()?'':data.chats[s.chat].key]
        if(a.bounds)first.unshift(stamp((g.bounds||a.bounds).start),stamp((g.bounds||a.bounds).end),focusName(focusRef()))
        rows.push([...first,...keys.map(k=>k==='hit'?+g.hit.toFixed(4):g[k]),g.writes,g.priced?+g.cost.toFixed(8):'',g.priced])
      }
      download(rows,$('#format').value,type)
    },'','导出文件')
  const preview=()=>{
    const list=$('#dimension').value===page&&query.trim()?listRows(page):null
    const tokens=list?list.reduce((sum,g)=>sum+g.total,0):a.total.total
    $('#export-total').textContent=scopeTime(a)+' · '+whole(tokens)+' Token'+(list?' · 匹配 '+whole(list.length)+' 条':'')
    dialog.querySelector('[type=submit]').disabled=list?.length===0
  }
  $('#dimension').onchange=preview
  preview()
}


function navigate(to){
  if(page!==to){location.hash=to;return}
  listPage=0;query='';render()
}
function resetTable(){
  query='';listPage=0;sortKey=page==='sessions'?'end':rankBy;direction=-1
}
function resetPeriod(){
  traceFocus=null;traceBase='';listPage=0;step='auto';calendarMonth='';render()
}
async function sync(full=false){
  if(full&&status?.busy)return toast('请等当前更新完成后再重建索引')
  const scan=await api('sync',{full})
  status={...status,...scan}
  renderStatus()
  toast(full?'正在重建本机索引':scan.queued?'刷新已排队，本轮结束后再检查一次':'已开始检查新增用量')
  setTimeout(()=>poll(true),450)
}
async function act(id,key){
  if(restarting)return
  if(id==='menu')return document.body.classList.toggle('opened')
  if(id==='restart')return form('重启 Codex Meter？','<p class="restart-message">将重启本地服务并重新加载当前页面。已保存的设置和计量记录会保留，正在进行的计量会继续。</p>',restartApp,'','立即重启')
  if(id==='close')return dialog.close()
  if(id==='retry')return poll(true)
  if(id==='orb')return toggleOrb()
  if(!data)return
  if(id.startsWith('single-'))return ranking.command(id,key)
  if(id==='report-peak'){
    inspection=reports.peakScope(data,filters,prefs)
    if(inspection)inspectSessions()
    return
  }
  if(id==='report-clear'){
    reports.anchor=''
    return act('clear')
  }
  if(id.startsWith('report-'))return reports.command(id,key)
  switch(id){
    case 'settings':navigate('settings');break
    case 'help':modal('统计口径',help());break
    case 'sync':return sync()
    case 'rebuild':form('重建本机索引','<p>将重新读取所有日志，原始日志与设置保持不变。大量压缩历史可能需要几分钟。</p>',()=>sync(true),'','开始重建');break
    case 'theme':return save({theme:document.documentElement.dataset.theme==='dark'?'light':'dark'})
    case 'privacy':case 'privacy-setting':
      await save({private:!prefs.private})
      toast(prefs.private?'已隐藏会话标题、ID 与项目路径':'已关闭隐私模式')
      break
    case 'period':filters.range=key;resetPeriod();break
    case 'meter-start':return changeTimer('start',focusRef())
    case 'meter-stop':return changeTimer('stop')
    case 'chat-meter':
      if(!data.chats[key]?.ref)throw Error('请刷新后重试')
      return changeTimer('start',data.chats[key].ref)
    case 'focus-pick':return chooseFocus()
    case 'focus-more':picker.limit+=40;return showCandidates()
    case 'focus-set':return setFocus(key)
    case 'measure-compare':return compareTimers()
    case 'pair-swap':pair.ids.reverse();return loadPair()
    case 'pair-metric':pair.metric=key;return loadPair()
    case 'pair-open':dialog.close();switchLive(pair.ids[0]);break
    case 'pair-export':{
      if(!pair?.model)return
      const [x,y]=pair.model.sides
      download(comparisonCsv(pair.model,pairFilters()),'csv','compare-'+x.bounds.start+'-'+y.bounds.start,
        {from:x.from<y.from?x.from:y.from,to:x.to>y.to?x.to:y.to,hour:null})
      break
    }
    case 'live-range':switchLive(key);break
    case 'live-measure':liveMeasure=key;render();break
    case 'live-type':liveType=key;listPage=0;render();break
    case 'live-point':openLiveGroup('point',+key);break
    case 'trace-point':tracePoint(+key);break
    case 'trace-neighbor':focusPoint(traceIndex+Number(key));render();break
    case 'trace-peak':{
      const r=traceResult.peak
      if(!r)return
      const scope=analyze(data,{...activeFilters(),model:data.models[r.mi]},prefs)
      inspection={scope,side:'单次总量峰值',type:'chats',field:'total'}
      return detail(r.fid,0,'total')
    }
    case 'trace-type':traceType=key;query='';listPage=0;render();break
    case 'trace-base':chooseBaseline();break
    case 'trace-default':traceBase='';listPage=0;render();break
    case 'trace-reset-query':query='';listPage=0;render();break
    case 'inspect':case 'inspect-old':inspect(+key,id==='inspect-old');break
    case 'inspect-page':inspectSessions(+key);break
    case 'inspect-back':inspectSessions(inspectPage);break
    case 'dates':
      form('自定义日期',`<div class="dates"><label>开始日期<input required type="date" name="from" value="${a.from}" min="1970-01-01" max="${iso()}"></label>
        <label>结束日期<input required type="date" name="to" value="${a.to}" min="1970-01-01" max="${iso()}"></label></div>`,fd=>{
          const from=fd.get('from'),to=fd.get('to')
          if(from>to)throw Error('结束日期不能早于开始日期')
          Object.assign(filters,{from,to,range:'custom'});resetPeriod()
        },'','应用日期');break
    case 'project-filter':projectFilter();break
    case 'choose':filters.project=key===''?'':data.projects[key].name;dialog.close();listPage=0;render();break
    case 'other':
      form('会话筛选',`<label>来源${select('kind','会话来源',[['','全部来源'],...kinds.map((k,i)=>[i,k])],filters.kind)}</label>
        <label>归档状态${select('archive','归档状态',[['','全部状态'],[0,'仅未归档'],[1,'仅归档']],filters.archive)}</label>`,
        ()=>{filters.kind=$('#kind').value;filters.archive=$('#archive').value;listPage=0;render()},'','应用筛选')
      break
    case 'clear':Object.assign(filters,{project:'',model:'',kind:'',archive:''});resetTable();render();break
    case 'reset':filters={...defaultFilters(),range:'all'};ranking.reset();resetTable();resetPeriod();break
    case 'kpi':metric=key;if(key==='net'||key==='total')rankBy=key;render();break
    case 'split':splitMode=key;render();break
    case 'role':filters.kind=key;navigate('sessions');break
    case 'rank':
      rankBy=key;metric=key;splitMode='roles'
      if(page==='chats'){sortKey=key;direction=-1;listPage=0}
      render()
      break
    case 'recent':recentMode=key;render();break
    case 'project':case 'model':
      if(page==='live')return openLiveGroup(id,+key)
      filters[id]=id==='project'?data.projects[key].name:data.models[key]
      navigate('sessions');break
    case 'day':Object.assign(filters,{range:'custom',from:key,to:key});step='auto';navigate('sessions');break
    case 'month':calendarMonth=key;render();break
    case 'sort':
      direction=sortKey===key?-direction:key==='name'?1:-1;sortKey=key;listPage=0
      {const x=$('.scroll').scrollLeft;render();$('.scroll').scrollLeft=x}
      break
    case 'list-page':listPage=+key;render();$(page==='live'?'.live-list':'.data-table').scrollIntoView();break
    case 'chat':chatDetail(+key);break
    case 'chat-role':chatDetail(openChat,key);break
    case 'chat-page':chatDetail(openChat,chatRole,+key);break
    case 'parent-chat':
      if(openChat===+key)chatDetail(openChat,chatRole,chatPage)
      else chatDetail(+key)
      break
    case 'copy-chat':await navigator.clipboard.writeText(data.chats[openChat].key);$('#modal [data-action=copy-chat]').textContent='已复制';break
    case 'detail':return detail(+key,0,eventOrders.some(([k])=>k===inspection?.field)?inspection.field:'latest')
    case 'event-page':return detail(detailId,+key,eventOrder)
    case 'reload-detail':dialog.close();return poll(true)
    case 'copy':await navigator.clipboard.writeText(data.sessions[detailId].key);$('#modal [data-action=copy]').textContent='已复制';break
    case 'prices':prices();break
    case 'budget':form('设置月预算',`<label>每月总 Token<input type="number" required step="1" name="budget" min="0" max="9000000000000000" value="${prefs.budget}"></label>
      <p class="note">适用于全部项目。输入 0 关闭预算提醒。</p>`,fd=>save({budget:Number(fd.get('budget'))}),'','保存预算');break
    case 'export':exportDialog();break
    case 'detail-csv':{
      const btn=$('[data-action=detail-csv]'),scope=detailScope(),fid=detailId
      btn.disabled=true
      try{
        const result=await api('events?'+detailParams+'&all=1')
        if(!btn.isConnected||!dialog.open)return
        if(eventMismatch(result,scope.bySession.get(fid))){$('#events').innerHTML=staleMessage();return}
        download(eventRows(result.events),'csv','detail-'+fid,scope)
      }finally{btn.disabled=false}
      break
    }
    case 'trend-table':{
      const keys=['total','input','cache','output','reason','net','hit','active','count']
      modal('用量趋势 · 数据表',`<div class="scroll"><table><thead><tr><th>时段起点</th>${keys.map(k=>'<th>'+metrics[k]+'</th>').join('')}</tr></thead><tbody>
        ${chartPoints.map((g,i)=>`<tr><td>${action('trace-point',g.key,'trend','link',i)}</td>${keys.map(k=>'<td>'+exact(g,k)+'</td>').join('')}</tr>`).join('')}</tbody></table></div>`,'drawer')
      break
    }
  }
}
document.addEventListener('click',e=>{
  if(e.target.id==='chart-hit'){tracePoint(plotIndex(e.target,e));return}
  const button=e.target.closest('[data-action]')
  if(button){e.preventDefault();act(button.dataset.action,button.dataset.key).catch(err=>toast(err.message))}
  if(e.target.id==='background'||e.target.closest('aside a')||button?.dataset.action==='settings')document.body.classList.remove('opened')
  if(e.target===dialog){
    const r=dialog.getBoundingClientRect()
    if(e.clientX<r.left||e.clientX>r.right||e.clientY<r.top||e.clientY>r.bottom)dialog.close()
  }
})
function search(el){
  if(el.id!=='search'||el.value===query)return
  query=el.value
  listPage=0
  // Keep the native input connected so IME candidates and caret survive edits.
  const panel=$('.data-table')
  const head=panel.querySelector('.panel-head')
  const t=document.createElement('template')
  t.innerHTML=page==='trace'?tracking():analysis()
  const fresh=t.content.querySelector('.data-table')
  if(page==='trace')$('#view > .trace-summary').replaceWith(t.content.querySelector('.trace-summary'))
  else{
    head.querySelector('small').textContent=fresh.querySelector('h2 small').textContent
    $('#view > .strip').replaceWith(t.content.querySelector('.strip'))
  }
  panel.querySelectorAll(':scope > :not(.panel-head)').forEach(n=>n.remove())
  fresh.querySelectorAll(':scope > :not(.panel-head)').forEach(n=>panel.append(n))
}
// The browser can discard a composing input on navigation without delivering
// compositionend. Protect only the focused editor, never the entire dashboard.
function editingSearch(){
  if(!compositionTarget?.isConnected||compositionTarget!==document.activeElement)compositionTarget=null
  return !!compositionTarget
}
document.addEventListener('compositionstart',e=>{if(e.target.id==='search')compositionTarget=e.target})
document.addEventListener('compositionend',e=>{
  if(e.target!==compositionTarget)return
  compositionTarget=null
  if(e.target.isConnected)search(e.target)
})
document.addEventListener('focusout',e=>{
  if(e.target!==compositionTarget)return
  compositionTarget=null
  queueMicrotask(()=>{if(e.target.isConnected&&!editingSearch())search(e.target)})
})
document.addEventListener('input',e=>{if(!editingSearch()&&!e.isComposing)search(e.target)})
document.addEventListener('change',e=>{
  const el=e.target,v=el.value
  if(el.id.startsWith('report-'))return reports.command(el.id,el.type==='checkbox'?el.checked:v).catch(err=>toast(err.message))
  switch(el.id){
    case 'model-filter':filters.model=v;listPage=0;render();break
    case 'step':step=v;render();break
    case 'metric':metric=v;if(v==='total'||v==='net')rankBy=v;render();break
    case 'compare':compare=el.checked;render();break
    case 'trace-metric':traceMetric=v;listPage=0;render();break
    case 'trace-sort':traceSort=v;listPage=0;render();break
    case 'live-sort':liveSort=v;listPage=0;render();break
    case 'pair-0':case 'pair-1':pair.ids[+el.id.slice(-1)]=+v;loadPair().catch(err=>toast(err.message));break
    case 'live-history':if(v)switchLive(v);else switchLive('m60');break
    case 'event-order':detail(detailId,0,v).catch(err=>toast(err.message));break
    case 'unit':case 'theme':case 'refresh':save({[el.id]:el.id==='refresh'?+v:v}).catch(err=>toast(err.message));break
  }
})
document.addEventListener('pointermove',e=>{if(e.target.id==='chart-hit')plotTip(0,e)})
for(const name of ['pointerover','focusin','pointerout','focusout']){
  document.addEventListener(name,e=>{
    const col=e.target.closest('.live-column')
    if(!col||col.disabled||!a?.bounds)return
    $('#live-caption').textContent=name==='pointerover'||name==='focusin'?
      pointText(a.series[+col.dataset.key],liveMeasure,whole):'点击柱形，查看该时段的会话'
  })
}
function hideTip(){ $('#tip').hidden=true;if($('#marker'))$('#marker').hidden=true }
document.addEventListener('pointerout',e=>{if(e.target.id==='chart-hit')hideTip()})
document.addEventListener('focusin',e=>{if(e.target.id==='chart-hit')plotTip(+e.target.getAttribute('aria-valuenow')-1)})
document.addEventListener('focusout',e=>{if(e.target.id==='chart-hit')hideTip()})
document.addEventListener('keydown',e=>{
  if(e.key==='Escape'){hideTip();document.body.classList.remove('opened')}
  if(e.target.id==='chart-hit'&&e.key==='Enter'){
    e.preventDefault();tracePoint(+e.target.getAttribute('aria-valuenow')-1)
  }
  if(e.target.id==='chart-hit'&&['ArrowLeft','ArrowRight'].includes(e.key)){
    e.preventDefault();plotTip(+e.target.getAttribute('aria-valuenow')+(e.key==='ArrowLeft'?-2:0))
  }
})
window.addEventListener('hashchange',()=>{
  if(dialog.open)dialog.close()
  const next=route()
  if(next!=='singles')ranking.reset()
  if(next!=='report')reports.reset()
  if(next!=='trace'){traceFocus=null;traceBase='';traceResult=null;traceTimeline=[]}
  else if(!traceFocus){traceMetric=traceMetrics.includes(metric)?metric:rankBy;traceSort='impact'}
  if(next==='live'){liveSnapshot=null;liveWindow=String(activeTimer(timers)||liveWindow||'m60')}
  page=next;resetTable();nav();render();window.scrollTo(0,0)
  if(page==='live')poll(polling)
})
window.addEventListener('scroll',hideTip,{passive:true})
matchMedia('(prefers-color-scheme:dark)').addEventListener('change',applyTheme)
dialog.addEventListener('close',()=>{if(!dialog.open){openChat=null;inspection=null;chatPage=0;chatRole='';picker=null;pair=null;dialog.replaceChildren()}})
document.addEventListener('visibilitychange',()=>{if(!document.hidden)poll()})
document.addEventListener('resume',()=>poll())
window.addEventListener('pagehide',()=>{panelLink?.abort();panelLink=null})
window.addEventListener('pageshow',e=>{if(e.persisted)poll()})
dialog.addEventListener('cancel',e=>{if(restarting)e.preventDefault()})
const reports=new Reports({action,icon,tabs,html,api,saveBlob,render})
const ranking=new RankingPage({action,icon,tabs,html,api,dialog,modal,form,select,download,
  track,whole,percent,kinds,strip,pager,render})
init();resetTable();poll(true)
setInterval(()=>{if($('#elapsed'))$('#elapsed').textContent=duration(Date.now()-activeTimer(timers))},1000)
setInterval(()=>{if(!document.hidden||Date.now()-lastPoll>45000)poll(false)},2500)
