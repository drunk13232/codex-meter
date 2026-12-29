// Overview and activity windows share the same counters and grouping rules.
export const pad = n => String(n).padStart(2,'0')
export function iso(d=new Date()) {
  return `${d.getFullYear()}-${pad(d.getMonth()+1)}-${pad(d.getDate())}`
}
export const date = day => new Date(day + 'T12:00:00')
export const shift = (day,n) => {const d=date(day); d.setDate(d.getDate()+n);return iso(d)}
export const days = (a,b) => Math.round((date(b)-date(a))/86400000)+1
export function parseKey(n){
  const k = String(n)
  return k.slice(0,4)+'-'+k.slice(4,6)+'-'+k.slice(6,8)
}
export function decode(data){
  const projects = data.projects.map((name,i)=>({name,i,label:name.split('/').filter(Boolean).pop()||name}))
  const counts = new Map()
  for(const p of projects) counts.set(p.label,(counts.get(p.label)||0)+1)
  for(const p of projects) if(counts.get(p.label)>1) p.label=p.name.split('/').slice(-2).join('/')+' · '+(p.i+1)
  data.projects=projects
  let first=iso()
  data.chats??={}
  data.byRef=new Map()
  for(const [id,[key,title,resolved,ref]] of Object.entries(data.chats)){
    data.chats[id]={id:+id,key,title,resolved,ref}
    if(ref)data.byRef.set(ref,data.chats[id])
  }
  for(const [id,s] of Object.entries(data.sessions)){
    const [key,title,project,kind,archived,chat=+id]=s
    const group=data.chats[chat]??={id:chat,key,title,resolved:!kind}
    if(!kind&&!group.title&&title)group.title=title
    data.sessions[id]={id:+id,key,title:title||`会话 · ${key.slice(-8)}`,project,kind,archived,chat}
  }
  const weekdays=new Map()
  data.rows=data.rows.map(row=>{
    const time=row[1],day=parseKey(time)
    if(day<first)first=day
    if(!weekdays.has(day))weekdays.set(day,(date(day).getDay()+6)%7)
    return decodeRow(data,row,day,time%100,weekdays.get(day))
  })
  data.first=first
  return data
}
export function decodeRow(data,[fid,,mi,input,cache,output,reason,total,writes,count,peak,start,end],day,hour,weekday){
  const s=data.sessions[fid],fresh=Math.max(0,input-cache)
  return {fid,day,hour,weekday,mi,pi:s.project,kind:s.kind,
    chat:s.chat,archived:s.archived,input,cache,fresh,output,net:fresh+output,reason,total,writes,count,peak,start,end}
}
export function period(f,first,today=iso()){
  let from=today,to=today
  switch(f.range){
    case 'yesterday':from=to=shift(today,-1);break
    case '7':case '30':case '90': from=shift(today,1-Number(f.range));break
    case 'month':from=today.slice(0,8)+'01';break
    case 'all':from=first;break
    case 'custom':from=f.from;to=f.to;break
  }
  return {from,to,length:days(from,to)}
}
// The chart groups weeks starting at the first selected day. Calendar month
// keys can begin outside the selection, so clamp both ends to the plot.
export function chartPeriod(key,step,{from,to}){
  const start=step==='month'?key+'-01':key.slice(0,10)
  const end=step==='month'?shift(shift(start,32).slice(0,7)+'-01',-1):
            step==='week'?shift(start,6):start
  return {range:'custom',from:start<from?from:start,to:end>to?to:end,
          hour:step==='hour'?Number(key.slice(11,13)):null}
}
export const groupFields={chats:'chat',projects:'pi',models:'mi',sessions:'fid',roles:'kind'}
export function blank(key){
  return {key,total:0,input:0,fresh:0,cache:0,writes:0,output:0,reason:0,net:0,hit:0,count:0,peak:0,
          cost:0,priced:0,active:0,avg:0,start:Infinity,end:0,ids:new Set(),models:new Set()}
}
export function credit(g,r,rate){
  g.total+=r.total
  g.input+=r.input
  g.cache+=r.cache
  g.writes+=r.writes
  g.output+=r.output
  g.reason+=r.reason
  g.count+=r.count
  g.peak=Math.max(g.peak,r.peak)
  g.fresh+=r.fresh
  g.net+=r.net
  g.hit=g.input?100*g.cache/g.input:0
  g.start=Math.min(g.start,r.start)
  g.end=Math.max(g.end,r.end)
  g.ids.add(r.fid)
  g.models.add(r.mi)
  g.active=g.ids.size
  g.avg=g.count?g.total/g.count:0
  if(rate){
    g.cost+=(r.fresh*rate[0]+r.cache*rate[1]+r.output*rate[2])/1e6
    g.priced+=r.total
  }
}
function group(map,key,r,rate){
  if(!map.has(key))map.set(key,blank(key))
  credit(map.get(key),r,rate)
}
export function analyze(data,filters,prefs,today=iso()){
  const {from,to,length}=period(filters,data.first,today)
  const hour=Number.isInteger(filters.hour)?filters.hour:null
  const prior=filters.compareFrom||shift(from,-length)
  const priorEnd=filters.compareUntil||shift(prior,length-1)
  const total=blank(),prev=blank(),month=blank()
  const byProject=new Map(),byModel=new Map(),bySession=new Map(),byDay=new Map(),byChat=new Map()
  const rows=[],calendar=new Map(),lastRows=[],roles=[blank(0),blank(1),blank(2)]
  const rates=data.models.map(m=>Object.hasOwn(prefs.rates,m)?prefs.rates[m]:null)
  const monthStart=today.slice(0,8)+'01'
  for(const r of data.rows){
    const rate=rates[r.mi]
    if(r.day>=monthStart && r.day<=today)credit(month,r,rate)
    if(hour!==null&&r.hour!==hour||
       filters.project&&data.projects[r.pi].name!==filters.project ||
       filters.model&&data.models[r.mi]!==filters.model ||
       filters.kind!=='' && r.kind!==Number(filters.kind) ||
       filters.archive!=='' && r.archived!==Boolean(+filters.archive))continue
    if(r.day>=prior&&r.day<=priorEnd){
      credit(prev,r,rate)
      lastRows.push(r)
    }
    if(r.day<from||r.day>to)continue
    rows.push(r)
    credit(total,r,rate)
    credit(roles[r.kind],r,rate)
    group(byChat,r.chat,r,rate)
    group(byProject,r.pi,r,rate)
    group(byModel,r.mi,r,rate)
    group(bySession,r.fid,r,rate)
    group(byDay,r.day,r,rate)
    group(calendar,r.weekday*24+r.hour,r,rate)
  }
  for(const g of byChat.values()){
    g.parts=[0,0,0]
    g.partsNet=[0,0,0]
    g.projects=new Set()
    for(const fid of g.ids){
      const s=data.sessions[fid],v=bySession.get(fid)
      g.parts[s.kind]+=v.total
      g.partsNet[s.kind]+=v.net
      g.projects.add(s.project)
    }
  }
  const sorted=map=>[...map.values()].sort((a,b)=>b.total-a.total)
  return {from,to,length,hour,model:filters.model||'',prior,priorEnd,total,prev,month,rows,lastRows,calendar,byDay,bySession,byChat,roles,
          projects:sorted(byProject),models:sorted(byModel),sessions:sorted(bySession),chats:sorted(byChat)}
}
// Reconcile the list summary with its search results. Re-aggregate matching
// source rows so distinct sessions, models and weighted hit rates stay exact.
export function summarize(rows,type,groups,models=[],rates={}){
  const ids=new Set(groups.map(g=>g.key)),field=groupFields[type]
  const total=blank(),roles=[blank(0),blank(1),blank(2)]
  let peak=null
  for(const r of rows){
    if(!ids.has(r[field]))continue
    const model=models[r.mi],rate=Object.hasOwn(rates,model)?rates[model]:null
    credit(total,r,rate)
    credit(roles[r.kind],r,rate)
    if(!peak||r.peak>peak.peak)peak=r
  }
  return {total,roles,peak}
}
// Align the union of both periods by stable numeric keys from one snapshot.
// A missing baseline is distinct from a measured value of zero.
export function changes(a,type,field,comparable){
  const dim=groupFields[type]
  const items=new Map()
  function collect(rows,side){
    for(const r of rows){
      const key=r[dim]
      if(!items.has(key))items.set(key,{key,current:0,previous:comparable?0:null,nowCount:0,oldCount:0,
        projects:new Set(),ids:new Set(),
        currentInput:0,previousInput:0})
      const item=items.get(key)
      if(field==='active')item[side]=(item[side+'Ids']??=new Set()).add(r.fid).size
      else if(field==='hit'){
        item[side]+=r.cache
        item[side+'Input']+=r.input
      }else item[side]+=r[field]
      item[side==='current'?'nowCount':'oldCount']+=r.count
      item.projects.add(r.pi)
      item.ids.add(r.fid)
    }
  }
  collect(a.rows,'current')
  if(comparable)collect(a.lastRows,'previous')
  return [...items.values()].map(item=>{
    if(field==='hit'){
      item.current=item.currentInput?100*item.current/item.currentInput:null
      item.previous=item.previousInput?100*item.previous/item.previousInput:null
    }
    item.delta=item.current!==null&&item.previous!==null?item.current-item.previous:null
    return item
  })
}
export function buckets(a,step,previous=false){
  const cache=a.buckets??=new Map(),cacheKey=step+previous
  if(cache.has(cacheKey))return cache.get(cacheKey)
  const map=new Map(),dayKeys=new Map()
  const from=previous?a.prior:a.from, n=a.length
  let weekStart=from
  for(let i=0;i<n;i++){
    const day=shift(from,i)
    if(i%7===0)weekStart=day
    const base=step==='week'?weekStart:step==='month'?day.slice(0,7):day
    dayKeys.set(day,base)
    for(let j=0;j<(step==='hour'?24:1);j++){
      const k=step==='hour'?day+' '+pad(j)+':00':base
      if(!map.has(k))map.set(k,step==='day'&&!previous&&a.byDay.has(k)?a.byDay.get(k):blank(k))
    }
  }
  if(step!=='day'||previous){
    for(const r of previous?a.lastRows:a.rows){
      const key=step==='hour'?r.day+' '+pad(r.hour)+':00':dayKeys.get(r.day)
      credit(map.get(key),r,null)
    }
  }
  const result=[...map.values()]
  cache.set(cacheKey,result)
  return result
}
export function csv(rows){
  function field(v){
    let s=String(v??'')
    if(typeof v==='string' && /^[\s\u0000-\u001f]*[=+\-@＝＋－＠]/.test(s))s="'"+s
    return '"'+s.replaceAll('"','""')+'"'
  }
  return '\ufeff'+rows.map(row=>row.map(field).join(',')).join('\r\n')
}
