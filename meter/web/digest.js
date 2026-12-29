import {analyze,buckets,date,decodeRow,iso,pad,parseKey,shift} from './stats.js'

export const cycles={day:'日报',week:'周报',month:'月报'}
const previous={day:'昨天同期',week:'上周同期',month:'上月同期'}
const previousFull={day:'前一天',week:'前一周',month:'前一个月'}
const titleDate=(lo,hi)=>lo===hi?lo:lo+' 至 '+hi
const monthStart=day=>day.substring(0,8)+'01'
const nextMonth=day=>monthStart(shift(monthStart(day),32))
const hms=d=>[d.getHours(),d.getMinutes(),d.getSeconds()].map(pad).join(':')
const sourceNames=['主会话','子代理','自动审核']
const caseName=['未归档','仅归档']

// Calendar arithmetic uses local dates, not 24-hour millisecond offsets.
export function reportPeriod(mode,anchor,now,first){
  const today=iso(now)
  const d=anchor&&anchor<today?anchor:today
  const from=mode==='day'?d:mode==='week'?shift(d,-((date(d).getDay()+6)%7)):monthStart(d)
  const next=mode==='month'?nextMonth(from):shift(from,mode==='week'?7:1)
  const prior=mode==='month'?monthStart(shift(from,-1)):shift(from,mode==='week'?-7:-1)
  const open=next>today
  const to=open?today:shift(next,-1)
  let priorEnd=shift(from,-1),reason='',baseCut=0
  if(open){
    const match=mode==='month'?prior.slice(0,8)+today.slice(-2):shift(today,mode==='day'?-1:-7)
    const clock=date(match)
    clock.setHours(now.getHours(),now.getMinutes(),now.getSeconds(),now.getMilliseconds())
    if(match>priorEnd||iso(clock)!==match||hms(clock)!==hms(now)){
      reason='上期没有对应的日期或时刻'
    }else{
      priorEnd=match
      baseCut=clock.getTime()
    }
  }
  if(!reason&&prior<first)reason='上期历史不足'
  const at=open?' · 截至 '+hms(now):''
  return {mode,from,to,next,prior,priorEnd,open,today,reason,cut:open?now.getTime():0,baseCut:reason?0:baseCut,
    title:'用量'+cycles[mode],period:titleDate(from,to)+at,basePeriod:titleDate(prior,priorEnd)+at,
    compare:open?previous[mode]:previousFull[mode],previousDay:shift(from,-1)}
}

const splitAt=(r,cut)=>r.start<cut&&r.end>=cut
export function reportCuts(a,period){
  return [period.cut,period.baseCut].filter((cut,i)=>cut&&(i?a.lastRows:a.rows).some(r=>splitAt(r,cut)))
}

function before(rows,cut,edges,data){
  if(!cut)return rows
  const models=new Map(data.models.map((name,i)=>[name,i]))
  const replacements=new Map()
  for(const [fid,time,name,...values] of edges[cut]||[]){
    const mi=models.get(name),day=parseKey(time)
    if(mi===undefined||!data.sessions[fid])throw Error('索引已更新，请刷新后重试')
    const r=decodeRow(data,[fid,time,mi,...values],day,time%100,(date(day).getDay()+6)%7)
    replacements.set([fid,mi,day,r.hour].join('/'),r)
  }
  const result=[]
  for(const r of rows){
    if(r.start>=cut)continue
    if(r.end<cut){result.push(r);continue}
    const clipped=replacements.get([r.fid,r.mi,r.day,r.hour].join('/'))
    if(!clipped||clipped.start!==r.start||clipped.end>=cut)throw Error('分时记录已变化，请刷新后重试')
    result.push(clipped)
  }
  return result
}

export function clippedReport(data,a,period,prefs,edges){
  // An uncut calendar period is already aggregated, including both periods.
  if(!period.cut&&!period.reason)return a
  const rows=before(a.rows,period.cut,edges,data)
  const prior=period.reason?[]:before(a.lastRows,period.baseCut,edges,data)
  const f={range:'custom',from:period.from,to:period.to,compareFrom:period.prior,
    compareUntil:period.priorEnd,kind:'',archive:''}
  return analyze({...data,rows:rows.concat(prior)},f,prefs,period.today)
}

export const integer=v=>Math.round(v).toLocaleString('en-US')
export const percent=v=>v.toLocaleString('en-US',{maximumFractionDigits:1})+'%'
export const hitText=t=>t.input?percent(100*t.cache/t.input):'—'
export const costText=t=>t.cost==null?'':(t.cost>0&&t.cost<.01?'低于 $0.01':'$'+t.cost.toLocaleString('en-US',{minimumFractionDigits:2,maximumFractionDigits:2}))
export const share=(n,d)=>d?percent(100*n/d):'—'
const baseName=s=>String(s).split(/[\\/]/).filter(Boolean).pop()?.replace(/[\u0000-\u001f\u007f\u202a-\u202e\u2066-\u2069]/g,' ').trim()||'未命名'
function totals(t,price){
  const {total,net,input,cache,fresh,output,reason,count,active,peak}=t
  return {total,net,input,cache,fresh,output,reason,count,active,peak,
    cost:price&&t.priced&&t.priced===total?t.cost:null}
}

export function comparisonText(current,prior,period){
  if(period.reason)return period.reason+'，未计算变化'
  if(!prior)return period.compare+'为 0，未计算变化率'
  const diff=current-prior
  if(!diff)return '与'+period.compare+'持平'
  const v=100*Math.abs(diff)/prior
  return '较'+period.compare+(diff>0?'增加':'减少')+(v<.1?'不足 0.1%':' '+percent(v))
}

// Both formats are built from this allowlist. No raw session objects, chat
// titles, ids, paths or hashed conversation identifiers enter the renderer.
export function digest(a,data,period,filters,options){
  const {basis}=options
  const includeCost=!!options.includeCost&&!data.private
  const names=!!options.names&&!data.private
  const ranked=(type,label)=>{
    const list=[...a[type]].sort((x,y)=>y[basis]-x[basis]||y.total-x.total||x.key-y.key)
    const labels=list.map(g=>baseName(type==='projects'?data.projects[g.key].name:data.models[g.key]))
    const frequencies=new Map()
    for(const name of labels)frequencies.set(name,(frequencies.get(name)||0)+1)
    return list.map((g,i)=>({
      name:names?labels[i]+(frequencies.get(labels[i])>1?' · '+pad(i+1):''):label+' '+pad(i+1),
      amount:g[basis],total:g.total,net:g.net}))
  }
  const byHour=period.mode==='day'
  const points=buckets(a,byHour?'hour':'day').map(g=>({
    name:byHour?g.key.slice(-5):g.key,amount:g[basis],total:g.total,net:g.net,count:g.count}))
  if(byHour&&period.cut)points.length=new Date(period.cut).getHours()+1
  const peak=points.reduce((best,g)=>g.amount>best.amount?g:best)
  const total=totals(a.total,includeCost),prev=period.reason?null:totals(a.prev,includeCost)
  const tags=[filters.project&&(names?'项目 '+baseName(filters.project):'已限定项目'),
    filters.model&&(names?'模型 '+baseName(filters.model):'已限定模型'),
    filters.kind!==''&&sourceNames[+filters.kind],filters.archive!==''&&caseName[+filters.archive]].filter(Boolean)
  return {period,basis,metric:basis==='net'?'去缓存用量':'总 Token',names,
    scope:tags.join(' · ')||'全部用量',total,prev,points,byHour,
    peak:peak.amount?peak:null,change:comparisonText(total[basis],prev?.[basis],period),
    activeDays:a.byDay.size,chats:a.chats.length,
    roles:a.roles.map((r,i)=>({name:sourceNames[i],amount:r[basis],total:r.total,net:r.net})),
    projects:ranked('projects','项目'),models:ranked('models','模型'),
    warning:options.warning||''}
}

// Render arbitrary user-provided labels only as text inside Markdown tables.
const safe=s=>String(s).replace(/[&<>|\\`*_~\[\]()!#]/g,c=>'&#'+c.charCodeAt(0)+';')
export function markdown(m){
  const {period:p,total:t,prev,metric,basis}=m
  const lines=['# Codex Meter · '+p.title,'',p.period+'（本地时间）','',
    '范围为'+safe(m.scope)+'。'+(m.names?'包含项目及模型名称。':'项目和模型按本期用量排名编号。'),'',
    '**'+metric+' '+integer(t[basis])+'**　'+m.change,'']
  if(m.warning)lines.push('> '+m.warning,'')
  if(prev)lines.push('对照期间为 '+p.basePeriod+'。','')
  const values=[['总 Token','total'],['去缓存用量','net'],['输入','input'],['未缓存输入','fresh'],['缓存输入','cache'],
    ['输出','output'],['推理输出','reason'],['缓存命中率','hit'],['用量记录','count'],['活跃会话','active'],['单次总量峰值','peak']]
  if(t.cost!=null)values.push(['估算费用（USD）','cost'])
  const val=(g,k)=>!g?'—':k==='hit'?hitText(g):k==='cost'?g.cost?.toFixed(6)??'—':integer(g[k])
  lines.push('| 指标 | 本期 | 上期 |','| --- | ---: | ---: |',
    ...values.map(([name,k])=>`| ${name} | ${val(t,k)} | ${val(prev,k)} |`),'',
    `本期活跃 ${m.activeDays} 天，涉及 ${m.chats} 组对话、${m.projects.length} 个项目和 ${m.models.length} 个模型。`,'')
  if(m.peak)lines.push(`按${metric}统计，峰值时段为 ${m.peak.name}，共 ${integer(m.peak.amount)} Token。`,'')
  for(const [title,groups] of [['来源',m.roles],['项目',m.projects],['模型',m.models]]){
    lines.push('## '+title+'用量','','| '+title+' | 总 Token | 去缓存用量 | 占比（'+metric+'） |','| --- | ---: | ---: | ---: |',
      ...groups.map(g=>`| ${safe(g.name)} | ${integer(g.total)} | ${integer(g.net)} | ${share(g.amount,t[basis])} |`),'')
  }
  lines.push('## '+(m.byHour?'分时':'每日')+'用量','','| 时段起点 | 总 Token | 去缓存用量 | 记录数 |','| --- | ---: | ---: | ---: |',
    ...m.points.map(g=>`| ${g.name} | ${integer(g.total)} | ${integer(g.net)} | ${integer(g.count)} |`),'',
    '仅包含本机已索引的日志。去缓存用量为未缓存输入加输出，推理输出已计入输出。'+
    (t.cost!=null?'费用按当前自填单价估算，实际费用以账单为准。':''),'')
  return lines.join('\n')
}
