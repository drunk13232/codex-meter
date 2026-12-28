import {pad,iso,date,shift,days,decode,analyze,blank,buckets,csv} from './stats.js'

const $=s=>document.querySelector(s)
const html=s=>String(s??'').replaceAll('&','&amp;').replaceAll('<','&lt;').replaceAll('>','&gt;').replaceAll('"','&quot;').replaceAll("'","&#39;")
const paths={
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
const pages={overview:['用量总览','home'],calendar:['活跃日历','calendar'],chats:['对话分析','threads'],sessions:['会话明细','chat'],projects:['项目分析','folder'],models:['模型分析','box'],cost:['额度与费用','coin'],settings:['设置与数据','gear']}
const colors=['#555bea','#17b79c','#f49a45','#8a61d9','#388be5','#e85b83']
const metrics={total:'总 Token',input:'输入 Token',output:'输出 Token',hit:'缓存命中率',net:'去缓存用量',cache:'缓存输入',fresh:'未缓存输入',reason:'推理输出',count:'用量记录',active:'活跃会话',peak:'单次峰值',avg:'平均每次',cost:'估算费用'}
const kinds=['主会话','子代理','自动审核']
const defaultFilters=()=>({range:'30',from:'',to:'',project:'',model:'',kind:'',archive:''})
let data,prefs,status,a,filters=defaultFilters(),page='overview',metric='total',step='auto',compare=false
let sortKey='total',direction=-1,query='',listPage=0,chartPoints=[],previousPoints=[],calendarMonth=iso().slice(0,7)
let tipTimer,lastFetch=0,lastPoll=0,polling=false,shownDay=iso(),detailId=0,detailParams='',forceNext=false,composing=false
let splitMode='roles',rankBy='total',lastAnalysis='',openChat=null,chatPage=0,chatRole='',recentMode='chats'
const roleColors=[colors[0],colors[1],colors[2]]
const listNames={chats:'对话',projects:'项目',models:'模型',sessions:'会话'}
const newTotals=()=>rankBy==='net'?'去缓存用量':'总 Token'
const dialog=$('#modal')
const auth=location.hash.slice(1)
if(/^[\w-]{43}$/.test(auth)){
  sessionStorage.setItem('meter',auth)
  history.replaceState({},'',location.pathname)
}
const token=sessionStorage.getItem('meter')||''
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
async function api(endpoint,body){
  const res=await fetch('/api/'+endpoint,{method:body?'POST':'GET',headers:{'X-Meter':token,...body?{'Content-Type':'application/json'}:{}},body:body?JSON.stringify(body):undefined,signal:AbortSignal.timeout(20000)})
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
  $('#nav').innerHTML=Object.entries(pages).slice(0,-1).map(([k,[name,symbol]],i)=>`${i===0?'<small>数据概览</small>':i===2?'<small>用量分析</small>':k==='cost'?'<small>管理</small>':''}<a href="#${k}" ${page===k?'aria-current="page"':''}>${icon(symbol,19)}${name}</a>`).join('')
  $('[data-action=settings]').innerHTML=icon('gear',19)+'设置与数据'
  $('[data-action=settings]').classList.toggle('active',page==='settings')
  $('#heading').textContent=pages[page][0]
  document.title=pages[page][0]+' · Codex Meter'
  $('[data-action=export]').hidden=page==='settings'
}
function init(){
  nav()
  $('[data-action=sync]').innerHTML=icon('sync')
  $('[data-action=menu]').innerHTML=icon('menu',21)
  $('[data-action=export]').innerHTML=icon('export',16)+'导出<span>数据</span>'
  applyTheme()
}
function renderStatus(){
  if(!status)return
  const s=status
  const warn=s.error||s.failed||data?.errors.length
  const busy=s.busy&&(!s.updated||s.total-s.done>1||s.seconds>0.9||s.linking)
  $('#status').innerHTML=`<i class="dot ${warn?'warn':busy?'busy':''}"></i>${busy?'索引中 '+whole(s.done)+' / '+whole(s.total):s.updated?'更新于 '+when(s.updated,true).slice(11):'正在检查日志'}`
  $('[data-action=sync]').classList.toggle('spin',s.busy)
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
async function poll(force=false){
  if(polling){forceNext=forceNext||force;return}
  polling=true
  lastPoll=Date.now()
  try{
    const last=prefs
    status=await api('status')
    const privacyChanged=data&&status.prefs.private!==data.private
    prefs=status.prefs
    const prefsChanged=!!last&&JSON.stringify(last)!==JSON.stringify(prefs)
    if(!last||prefsChanged)applyTheme()
    if(privacyChanged&&dialog.open)dialog.close()
    if(privacyChanged){filters.project='';query='';$('#view').replaceChildren();$('#filters').replaceChildren();hideTip()}
    const canRefresh=!composing&&!dialog.open&&document.visibilityState==='visible'
    if(force||!data||privacyChanged||canRefresh&&(shownDay!==iso()||data.version!==status.version&&(!status.busy||Date.now()-lastFetch>3200))){
      const newer=decode(await api('data'))
      if(newer.private!==prefs.private){forceNext=true;return}
      if(!force&&!privacyChanged&&data&&(dialog.open||composing))return
      data=newer;shownDay=iso();lastFetch=Date.now()
      lastAnalysis=''
      if(filters.project&&!data.projects.some(p=>p.name===filters.project))filters.project=''
      if(filters.model&&!data.models.includes(filters.model))filters.model=''
      if(page!=='settings'||force||!a||privacyChanged)render(true)
      else updateDiagnostics()
    }else if(prefsChanged&&canRefresh)render(true)
    renderStatus()
  }catch(err){disconnected(err)}
  finally{polling=false;if(forceNext){forceNext=false;poll(true)}}
}
async function save(change){
  prefs=await api('settings',{...prefs,...change})
  applyTheme()
  if(prefs.private!==data.private){
    $('#view').innerHTML='';$('#filters').innerHTML='';$('#tip').hidden=true
    filters.project='';query='';await poll(true)
  }else render()
}
function filterBar(){
  if(page==='settings'){$('#filters').innerHTML='';return}
  const ranges=[['today','今天'],['yesterday','昨天'],['7','近 7 天'],['30','近 30 天'],['month','本月'],['all','全部']]
  const more=Number(filters.kind!=='')+Number(filters.archive!=='')
  const txt=filters.range==='custom'?a.from+' 至 '+a.to:a.length===1?a.from:dateText(a.from)+' – '+dateText(a.to)
  $('#filters').innerHTML=`<div class="toolbar">
    <div class="ranges">${ranges.map(([key,name])=>action('period',name,'',filters.range===key?'on':'',key)).join('')}</div>
    ${action('dates',html(txt),'calendar','datebtn '+(filters.range==='custom'?'active':''))}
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
  const signature=JSON.stringify([filters,prefs.rates,iso()])
  if(lastAnalysis!==signature){
    a=analyze(data,filters,prefs)
    lastAnalysis=signature
  }
  nav();filterBar();limitRail()
  const pending=page==='chats'&&pendingChats()
  $('[data-action=export]').disabled=pending
  $('#view').innerHTML=pending?`<div class="panel empty">${icon('threads',30)}<h2>正在关联主对话和子会话</h2><p>完成后自动显示汇总。你可以先查看原始会话明细。</p><a class="link" href="#sessions">查看会话明细 ${icon('right',14)}</a></div>`:
    page==='settings'?settings():page==='cost'?costView():!a.rows.length?empty():page==='overview'?overview():page==='calendar'?calendar():analysis()
  if(old&&$('#search')){$('#search').focus({preventScroll:true});$('#search').setSelectionRange(...old)}
  else if(focus)document.getElementById(focus)?.focus({preventScroll:true})
  if(scroll.length)document.querySelectorAll('#view .scroll').forEach((el,i)=>el.scrollLeft=scroll[i]||0)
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
  chartPoints=buckets(a,actual)
  if(actual==='hour'&&a.to===iso()){
    const now=iso()+' '+pad(new Date().getHours())+':00'
    chartPoints=chartPoints.filter(g=>g.key<=now)
  }
  const canCompare=!!a.prev.total&&actual!=='month'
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
  const high=chartPoints[values.indexOf(Math.max(...values))]
  return `<section class="panel trend">
    <div class="panel-head"><h2>用量趋势</h2><div class="tools">
    <button class="icon bare" data-action="trend-table" aria-label="查看趋势数据表" title="查看趋势数据表">${icon('table',16)}</button>
    ${select('metric','趋势指标',Object.entries(metrics).filter(([k])=>!['cost','avg','peak'].includes(k)),metric)}
    ${select('step','时间粒度',menu.map(([k,v])=>[k,k==='auto'?'自动 · '+menu.find(([z])=>z===actual)[1]:v]),step)}</div></div>
    <div class="legend"><span><i></i>${metrics[metric]}</span>${canCompare?`<label title="${a.prior} 至 ${shift(a.from,-1)}"><input type="checkbox" id="compare" ${compare?'checked':''}>对比上期</label>`:''}
    <b>峰值 ${caption(high)} · ${value(high,metric,true)}</b></div>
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
      <div id="chart-hit" role="slider" tabindex="0" aria-label="用量趋势，左右键切换数据点" aria-valuemin="1" aria-valuemax="${count}" aria-valuenow="1" data-max="${max}"></div>
    </div>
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
function plotTip(i,event){
  const hit=$('#chart-hit')
  if(!hit)return
  const r=hit.getBoundingClientRect(),n=chartPoints.length
  if(event)i=Math.round((event.clientX-r.left)/r.width*(n-1))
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
function roleBar(g){
  const parts=rankBy==='net'?g.partsNet:g.parts
  const text=parts.map((n,i)=>kinds[i]+' '+whole(n)).join(' · ')
  return `<div class="role-bar" role="img" aria-label="${text}" title="${text}">${parts.map((n,i)=>`<i style="width:${pc(n,g[rankBy])}%;background:${roleColors[i]}"></i>`).join('')}</div>`
}
function table(rows,type,brief=false){
  const cols=type==='chats'?['total','net','parts','active','end']:brief?['total','net','count','hit','end']:['total','net','input','cache','output','reason','hit',...type==='sessions'?[]:['active'],'count','peak','avg','cost','end']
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
      ${cols.map(k=>`<td>${k==='end'?when(g.end):k==='parts'?roleBar(g):label(g,k)}</td>`).join('')}</tr>`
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
  const best=a[page][0]
  listPage=Math.min(listPage,Math.max(0,Math.ceil(rows.length/size)-1))
  const info=page==='chats'?[['对话组数',whole(a.chats.length),whole(a.total.active)+' 个会话'],...a.roles.map((g,i)=>[kinds[i],label(g,rankBy),whole(g.active)+' 个会话 · '+percent(pc(g[rankBy],a.total[rankBy]))])]:
    [[name+'数',whole(a[page].length),'含用量的'+name],['总 Token',label(a.total,'total'),'去缓存 '+num(a.total.net)],
     ['平均每个'+name,num(a.total.total/a[page].length),'用量记录 '+whole(a.total.count)],['最高用量占比',percent(pc(best.total,a.total.total)),html(groupName(best,page))]]
  return strip(info)+
    `<section class="panel data-table"><div class="panel-head"><h2>${name}列表 <small>${whole(rows.length)}</small></h2>
      ${page==='chats'?tabs('rank',[['total','含缓存'],['net','去缓存']],rankBy):''}
      <label class="search">${icon('search',16)}<input type="search" id="search" value="${html(query)}" aria-label="搜索${name}" placeholder="${page==='chats'?'搜索对话、ID 或项目':page==='sessions'?'搜索会话、ID、项目或模型':'搜索'+name}"></label></div>
    ${rows.length?table(rows.slice(listPage*size,(listPage+1)*size),page)+pager(listPage,rows.length,size,'list-page'):'<div class="empty">没有匹配的记录</div>'}
    <p class="note">${page==='chats'?'按主对话归集，来源比例按'+newTotals()+'计算。点击对话查看每个来源的用量和关联会话。':'点击'+name+'查看'+(page==='sessions'?'每次用量详情':'关联会话')+'。左右滚动可查看更多指标。带 * 的费用仅包含已定价的用量。'}</p></section>`
}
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
  const ratio=pc(a.month.total,prefs.budget)
  const budget=prefs.budget?`<div class="quota-row"><div><span>本月预算</span><b>${percent(ratio)}</b></div>${track(ratio,ratio>=80?'#ee9146':'var(--accent)')}<small>${ratio>=100?'已超出预算':ratio>=80?'即将用完':'剩余 '+num(prefs.budget-a.month.total,true)}</small></div>`:''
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
  <p><b>统计边界</b>　只覆盖本机保留的日志。缺失、清理、跨设备、日志格式变更或手动复制会影响完整性。模型优先取响应记录，其次取轮次上下文。额度使用日志快照。</p></div>`
}
function settings(){
  const setting=(title,hint,control)=>`<div class="setting"><div><b>${title}</b><small>${hint}</small></div>${control}</div>`
  return `<section class="panel"><div class="panel-head"><h2>显示与刷新</h2></div>
    ${setting('外观','切换浅色、深色或跟随系统',select('theme','外观',[['light','浅色'],['dark','深色'],['system','跟随系统']],prefs.theme))}
    ${setting('数字格式','将鼠标停在数值上可查看完整数字',select('unit','数字格式',[['compact','K / M / B'],['cn','万 / 亿'],['full','完整数字']],prefs.unit))}
    ${setting('自动刷新','窗口打开后，仅检查变更的日志',select('refresh','自动刷新',[[15,'15 秒'],[30,'30 秒'],[60,'1 分钟'],[300,'5 分钟'],[0,'仅手动']],prefs.refresh))}
    ${setting('隐私模式','在界面与新导出中隐藏项目路径、会话标题和原始 ID。',action('privacy-setting',prefs.private?'已开启 · 关闭':'开启',prefs.private?'hidden':'eye'))}
    ${setting('费用估算','按模型自定义每百万 Token 的美元单价',action('prices','管理单价','coin'))}
    </section>
    <section class="panel source"><div class="panel-head"><h2>本机数据源</h2>${action('rebuild','重建索引','sync')}</div>
    <code>${html(data.home)}</code><p class="note">只读扫描 sessions 和 archived_sessions 中的 JSONL 与 Zstandard 压缩日志。会话名称来自 session_index.jsonl。程序只在本机提供面板，索引保存在 EXE 旁的 .meter 目录，不保存对话正文。显示时间采用系统本地时区。</p>
    <div id="diagnostics">${diagnostics()}</div></section>
    <section class="panel"><div class="panel-head"><h2>统计口径</h2><small>Codex Meter · v1.1</small></div>${help()}</section>`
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
    try{await submit(new FormData(f));dialog.close()}catch(err){$('#err').textContent=err.message;btn.disabled=false}
  }
}
function projectFilter(){
  modal('选择项目',`<label class="search">${icon('search')}<input type="search" id="project-query" autofocus placeholder="搜索项目名称或路径" aria-label="查找项目"></label><div id="choices"></div>`)
  const volumes=new Map()
  for(const r of data.rows){
    if(r.day<a.from||r.day>a.to||(filters.model&&filters.model!==data.models[r.mi])||
       (filters.kind!==''&&r.kind!==+filters.kind)||(filters.archive!==''&&r.archived!==!!+filters.archive))continue
    volumes.set(r.pi,(volumes.get(r.pi)||0)+r[rankBy])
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
  return [['时间','模型','输入','缓存输入','输出','推理输出','总 Token','缓存写入','模型上下文窗口'],...events.map(([,ms,m,i,c,o,r,t,w,win])=>[when(ms,true),m,i,c,o,r,t,w,win||''])]
}
function chatDetail(gid,role='',p=0){
  const g=a.byChat.get(gid)
  if(!g){toast('当前筛选下没有这组对话');return}
  const chat=data.chats[gid]
  if(pendingChats())return toast('对话归集完成后即可查看')
  openChat=gid;chatRole=role;chatPage=p
  const members=[...g.ids].map(fid=>a.bySession.get(fid)).sort((x,y)=>y[rankBy]-x[rankBy])
  const filtered=role===''?members:members.filter(v=>data.sessions[v.key].kind===+role)
  const tabsForGroup=[['','全部'],...kinds.map((k,i)=>[String(i),k]).filter(([k])=>members.some(v=>data.sessions[v.key].kind===+k))]
  modal('对话用量',`<div class="detail-meta"><h3>${html(groupName(g,'chats'))}</h3>
    <p>${html(projectsOf(g,true))}</p>
    <code>${html(chat.key)}</code>${prefs.private?'':action('copy-chat','复制 ID','copy','link')}
    <p>${a.from} 至 ${a.to} · ${html(filters.model||'全部模型')} · ${whole(g.active)} 个会话</p>
    ${chat.resolved?'':'<div class="notice">未找到主会话。此处仅汇总能关联的现有记录。</div>'}</div>
    ${strip([['总 Token',label(g,'total',true),'输入 '+num(g.input,true)],['去缓存用量',label(g,'net',true),'未缓存输入 '+num(g.fresh,true)],['输出 Token',label(g,'output',true),'推理 '+num(g.reason,true)],['缓存命中率',label(g,'hit'),'缓存输入 '+num(g.cache,true)]])}
    <section class="chat-parts"><h3>各来源用量</h3>${roleBar(g)}
      <div class="scroll"><table><thead><tr><th>来源</th><th>会话数</th><th>总 Token</th><th>去缓存用量</th><th>${newTotals()}占比</th></tr></thead>
      <tbody>${kinds.map((name,i)=>`<tr><td><span class="source-name"><i style="background:${roleColors[i]}"></i>${name}</span></td><td>${members.filter(v=>data.sessions[v.key].kind===i).length}</td>
        <td>${whole(g.parts[i])}</td><td>${whole(g.partsNet[i])}</td><td>${share(pc((rankBy==='net'?g.partsNet:g.parts)[i],g[rankBy]))}</td></tr>`).join('')}</tbody></table></div></section>
    <div class="panel-head"><h3>关联会话 · ${filtered.length}</h3>${tabs('chat-role',tabsForGroup,role)}</div>
    ${table(filtered.slice(p*12,p*12+12),'sessions',true)}${pager(p,filtered.length,12,'chat-page')}`,'drawer chat-drawer')
}
async function detail(fid,p=0){
  const s=data.sessions[fid],g=a.bySession.get(fid)
  if(!s||!g){toast('记录已更新，请再试一次');return}
  detailId=fid
  const params=new URLSearchParams({id:fid,from:a.from,until:shift(a.to,1),model:filters.model,page:p})
  detailParams=params.toString()
  modal('会话明细',`<div class="detail-meta">${pendingChats()?'':action('parent-chat',openChat===s.chat?'返回对话用量':'查看所属对话','threads','link',s.chat)}<h3>${html(s.title)}</h3><p>${html(data.projects[s.project].name)} · ${kinds[s.kind]} ${s.archived?' · 已归档':''}</p>
    <code>${html(s.key)}</code>${prefs.private?'':action('copy','复制 ID','copy','link')}
    <p>${a.from} 至 ${a.to} · ${html(filters.model||'全部模型')}</p></div>
    ${strip([['总 Token',label(g,'total',true),whole(g.count)+' 条记录'],['去缓存用量',label(g,'net',true),'缓存命中 '+percent(g.hit)],['推理输出',label(g,'reason',true),'全部输出 '+num(g.output,true)],['估算费用',html(value(g,'cost')),'美元 · 已定价部分']])}
    <div id="events" class="detail-events">正在读取逐次用量…</div>`,'drawer')
  const el=$('#events')
  try{
    const result=await api('events?'+params)
    if(!el.isConnected)return
    const exportRows=eventRows(result.events)
    el.innerHTML=`<div class="panel-head"><h3>逐次用量 · ${whole(result.total)}</h3>${action('detail-csv','导出全部明细','export','link')}</div>
      ${pager(p,result.total,50,'event-page')}
      <div class="scroll"><table><thead><tr>${exportRows[0].map(k=>'<th>'+k+'</th>').join('')}</tr></thead><tbody>
      ${exportRows.slice(1).map(row=>'<tr>'+row.map(v=>'<td>'+(typeof v==='number'?whole(v):html(v||'—'))+'</td>').join('')+'</tr>').join('')}</tbody></table></div>
      ${pager(p,result.total,50,'event-page')}`
  }catch(err){el.textContent=err.message}
}
function download(rows,format,name){
  const payload=format==='csv'?csv(rows):JSON.stringify(rows.slice(1).map(row=>Object.fromEntries(rows[0].map((k,i)=>[k,row[i]]))),null,2)
  const url=URL.createObjectURL(new Blob([payload],{type:format==='csv'?'text/csv;charset=utf-8':'application/json'}))
  const anchor=document.createElement('a')
  anchor.href=url;anchor.download='codex-'+name+'-'+a.from+'_'+a.to+'.'+format
  document.body.append(anchor);anchor.click();anchor.remove()
  setTimeout(()=>URL.revokeObjectURL(url),20000)
}
function exportDialog(){
  const options=[['day','每日用量'],['chats','按对话汇总'],['projects','项目汇总'],['models','模型汇总'],['sessions','会话列表']].filter(([type])=>type!=='chats'||!pendingChats())
  if(!a.total.count)return toast('当前范围没有可导出的数据')
  form('导出用量',`<p>${a.from} 至 ${a.to} · ${whole(a.total.total)} Token</p>
    <label>统计维度${select('dimension','统计维度',options,options.some(([k])=>k===page)?page:'day')}</label>
    <label>文件格式${select('format','文件格式',[['csv','CSV · Excel 兼容'],['json','JSON']],'csv')}</label>
    <p class="note">按当前日期、项目、模型及会话筛选导出。选择当前列表时保留搜索条件。${prefs.private?'已隐藏会话 ID、标题与项目路径。':'项目和会话导出可能包含名称、路径和会话 ID，共享前可开启隐私模式。'}</p>`,()=>{
      const type=$('#dimension').value
      const head={day:['日期'],projects:['项目路径'],models:['模型'],chats:['对话','对话 ID','项目','主会话记录',...kinds.map(s=>s+'总量'),...kinds.map(s=>s+'去缓存量'),'最近活动'],sessions:['会话','ID','项目','类型','归档','模型','最近活动','对话 ID']}[type]
      const keys=['total','input','cache','fresh','output','reason','net','hit','active','count','peak']
      const rows=[[...head,...keys.map(k=>metrics[k]+(k==='hit'?' (%)':'')),'缓存写入','估算费用 (USD)','已定价 Token']]
      const list=type==='day'?buckets(a,'day'):type===page?listRows(type):a[type]
      for(const g of list){
        const s=data.sessions[g.key]
        const first=type==='day'?[g.key]:type==='models'?[data.models[g.key]]:type==='projects'?[data.projects[g.key].name]:
         type==='chats'?[groupName(g,type),data.chats[g.key].key,projectsOf(g,true),data.chats[g.key].resolved?'已关联':'未找到',...g.parts,...g.partsNet,when(g.end,true)]:
         [s.title,s.key,data.projects[s.project].name,kinds[s.kind],s.archived?'是':'否',[...g.models].map(i=>data.models[i]).join(' / '),when(g.end,true),pendingChats()?'':data.chats[s.chat].key]
        rows.push([...first,...keys.map(k=>k==='hit'?+g.hit.toFixed(4):g[k]),g.writes,g.priced?+g.cost.toFixed(8):'',g.priced])
      }
      download(rows,$('#format').value,type)
    },'','导出文件')
}


function navigate(to){
  if(page!==to){location.hash=to;return}
  listPage=0;query='';render()
}
function resetTable(){
  query='';listPage=0;sortKey=page==='sessions'?'end':rankBy;direction=-1
}
function resetPeriod(){
  listPage=0;step='auto';calendarMonth='';render()
}
async function sync(full=false){
  if(status?.busy)return toast('索引正在更新')
  status=await api('sync',{full})
  renderStatus()
  toast(full?'正在重建本机索引':'已开始检查新增用量')
  setTimeout(()=>poll(true),450)
}
async function act(id,key){
  if(id==='menu')return document.body.classList.toggle('opened')
  if(id==='close')return dialog.close()
  if(id==='retry')return poll(true)
  if(!data)return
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
    case 'reset':filters={...defaultFilters(),range:'all'};resetTable();resetPeriod();break
    case 'kpi':metric=key;if(key==='net'||key==='total')rankBy=key;render();break
    case 'split':splitMode=key;render();break
    case 'role':filters.kind=key;navigate('sessions');break
    case 'rank':
      rankBy=key;metric=key;splitMode='roles'
      if(page==='chats'){sortKey=key;direction=-1;listPage=0}
      render()
      break
    case 'recent':recentMode=key;render();break
    case 'project':filters.project=data.projects[key].name;navigate('sessions');break
    case 'model':filters.model=data.models[key];navigate('sessions');break
    case 'day':Object.assign(filters,{range:'custom',from:key,to:key});step='auto';navigate('sessions');break
    case 'month':calendarMonth=key;render();break
    case 'sort':
      direction=sortKey===key?-direction:key==='name'?1:-1;sortKey=key;listPage=0
      {const x=$('.scroll').scrollLeft;render();$('.scroll').scrollLeft=x}
      break
    case 'list-page':listPage=+key;render();$('.data-table').scrollIntoView();break
    case 'chat':chatDetail(+key);break
    case 'chat-role':chatDetail(openChat,key);break
    case 'chat-page':chatDetail(openChat,chatRole,+key);break
    case 'parent-chat':
      if(openChat===+key)chatDetail(openChat,chatRole,chatPage)
      else chatDetail(+key)
      break
    case 'copy-chat':await navigator.clipboard.writeText(data.chats[openChat].key);$('#modal [data-action=copy-chat]').textContent='已复制';break
    case 'detail':return detail(+key)
    case 'event-page':return detail(detailId,+key)
    case 'copy':await navigator.clipboard.writeText(data.sessions[detailId].key);$('#modal [data-action=copy]').textContent='已复制';break
    case 'prices':prices();break
    case 'budget':form('设置月预算',`<label>每月总 Token<input type="number" required step="1" name="budget" min="0" max="9000000000000000" value="${prefs.budget}"></label>
      <p class="note">适用于全部项目。输入 0 关闭预算提醒。</p>`,fd=>save({budget:Number(fd.get('budget'))}),'','保存预算');break
    case 'export':exportDialog();break
    case 'detail-csv':{
      const btn=$('[data-action=detail-csv]')
      btn.disabled=true
      try{
        const result=await api('events?'+detailParams+'&all=1')
        download(eventRows(result.events),'csv','detail-'+detailId)
      }finally{btn.disabled=false}
      break
    }
    case 'trend-table':{
      const keys=['total','input','cache','output','reason','net','hit','active','count']
      modal('用量趋势 · 数据表',`<div class="scroll"><table><thead><tr><th>时段起点</th>${keys.map(k=>'<th>'+metrics[k]+'</th>').join('')}</tr></thead><tbody>
        ${chartPoints.map(g=>`<tr><td>${g.key}</td>${keys.map(k=>'<td>'+exact(g,k)+'</td>').join('')}</tr>`).join('')}</tbody></table></div>`,'drawer')
      break
    }
  }
}
document.addEventListener('click',e=>{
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
  t.innerHTML=analysis()
  const fresh=t.content.querySelector('.data-table')
  head.querySelector('small').textContent=fresh.querySelector('h2 small').textContent
  panel.querySelectorAll(':scope > :not(.panel-head)').forEach(n=>n.remove())
  fresh.querySelectorAll(':scope > :not(.panel-head)').forEach(n=>panel.append(n))
}
document.addEventListener('compositionstart',e=>{if(e.target.id==='search')composing=true})
document.addEventListener('compositionend',e=>{composing=false;search(e.target)})
document.addEventListener('input',e=>{if(!composing&&!e.isComposing)search(e.target)})
document.addEventListener('change',e=>{
  const el=e.target,v=el.value
  switch(el.id){
    case 'model-filter':filters.model=v;listPage=0;render();break
    case 'step':step=v;render();break
    case 'metric':metric=v;if(v==='total'||v==='net')rankBy=v;render();break
    case 'compare':compare=el.checked;render();break
    case 'unit':case 'theme':case 'refresh':save({[el.id]:el.id==='refresh'?+v:v}).catch(err=>toast(err.message));break
  }
})
document.addEventListener('pointermove',e=>{if(e.target.id==='chart-hit')plotTip(0,e)})
function hideTip(){ $('#tip').hidden=true;if($('#marker'))$('#marker').hidden=true }
document.addEventListener('pointerout',e=>{if(e.target.id==='chart-hit')hideTip()})
document.addEventListener('focusin',e=>{if(e.target.id==='chart-hit')plotTip(+e.target.getAttribute('aria-valuenow')-1)})
document.addEventListener('focusout',e=>{if(e.target.id==='chart-hit')hideTip()})
document.addEventListener('keydown',e=>{
  if(e.key==='Escape'){hideTip();document.body.classList.remove('opened')}
  if(e.target.id==='chart-hit'&&['ArrowLeft','ArrowRight'].includes(e.key)){
    e.preventDefault();plotTip(+e.target.getAttribute('aria-valuenow')+(e.key==='ArrowLeft'?-2:0))
  }
})
window.addEventListener('hashchange',()=>{
  if(dialog.open)dialog.close()
  page=route();resetTable();nav();render();window.scrollTo(0,0)
})
window.addEventListener('scroll',hideTip,{passive:true})
matchMedia('(prefers-color-scheme:dark)').addEventListener('change',applyTheme)
dialog.addEventListener('close',()=>{if(!dialog.open){openChat=null;chatPage=0;chatRole='';dialog.replaceChildren()}})
document.addEventListener('visibilitychange',()=>{if(!document.hidden)poll()})
init();resetTable();poll(true)
setInterval(()=>{if(!document.hidden||Date.now()-lastPoll>45000)poll(false)},2500)
