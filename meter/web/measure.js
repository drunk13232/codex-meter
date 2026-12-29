import {duration,stamp,interval} from './live.js'

// The picker includes conversations outside this time window so the user can
// choose an existing thread before sending the first message of a task.
export function candidates(data,window,focusName){
  const groups=new Map()
  for(const r of data.rows){
    const c=data.chats[r.chat]
    if(!c?.ref)continue
    if(!groups.has(c.id))groups.set(c.id,{chat:c,title:focusName(c.ref),projects:new Set(),last:0,total:0})
    const g=groups.get(c.id)
    g.last=Math.max(g.last,r.end)
    g.projects.add(data.projects[r.pi].name)
  }
  for(const r of window.rows){
    const g=groups.get(r.chat)
    if(g)g.total+=r.total
  }
  const items=[...groups.values()]
  for(const g of items){
    g.path=[...g.projects].join(' / ')
    g.search=[g.title,g.path,g.chat.key].join(' ').toLowerCase()
  }
  return items.sort((x,y)=>Number(y.total>0)-Number(x.total>0)||y.last-x.last||y.total-x.total)
}

export function pickList(items,query,current,limit,{action,html,num,when}){
  const q=query.trim().toLowerCase()
  const matches=q?items.filter(g=>g.search.includes(q)):items
  const rows=matches.slice(0,limit).map(g=>action('focus-set',
    `<b>${html(g.title)}<span>${g.total?num(g.total,true)+' Token':'时段内无用量'}</span></b>
     <small>${html(when(g.last)+' · '+g.path)}</small>`,'','choice'+(current===g.chat.ref?' on':''),g.chat.id)).join('')
  return (current?action('focus-set','解除锁定，查看全部对话','','choice unlock'):'')+
    (rows||'<p class="note">未找到匹配的对话。可等新响应写入后刷新。</p>')+
    (limit<matches.length?action('focus-more','再显示 '+Math.min(40,matches.length-limit)+' 条','','link'):'')
}

const measures=[
  ['total','总 Token'],['net','去缓存用量'],['fresh','未缓存输入'],['cache','缓存输入'],
  ['output','输出'],['reason','推理输出'],['hit','缓存命中率','%'],
  ['count','用量记录','条'],['time','计量时长','秒'],['pace','每分钟去缓存用量','Token / 分钟'],
  ['cost','估算费用','USD']
]
const names=['主会话','子代理','自动审核']

function readMetric(g,key){
  const t=g.total,ms=g.bounds.end-g.bounds.start
  if(g.missing)return null
  if(key==='time')return ms/1000
  if(!t.count)return null
  if(key==='cost'&&(!t.priced||t.priced!==t.total)||key==='hit'&&!t.input)return null
  if(key==='pace')return ms>=60000?t.net*60000/ms:null
  return t[key]
}
export function difference(key,x,y){
  if(x===null||y===null)return {delta:null,relative:null}
  const delta=x-y
  return {delta,relative:key==='hit'||!y?null:delta/y*100}
}

export function comparison(now,base,metric){
  const sides=[now,base]
  const make=(key,title,unit='Token',values=sides.map(s=>readMetric(s,key)))=>{
    const [x,y]=values
    return {key,title,unit,x,y,...difference(key,x,y)}
  }
  const rows=measures.map(m=>make(...m))
  const roles=names.map((name,i)=>make('role'+i,name+' · '+(metric==='net'?'去缓存':'总量'),'Token',
    sides.map(g=>g.missing||!g.total.count?null:g.roles[i][metric])))
  return {sides,rows,roles,metric,main:rows.find(r=>r.key===metric)}
}

function signed(n,fmt,digits=1){
  if(!n)return '0'
  const s=n<0?'−':'+'
  return s+(Math.abs(n)<10**(-digits)?'<'+10**(-digits):fmt(Math.abs(n),digits))
}
function display(row,n,ui,delta=false){
  if(n===null)return '—'
  const {key}=row,{fmt,whole}=ui
  if(key==='time')return (delta?n>0?'+':n<0?'−':'':'')+
    (Math.abs(n)<60?fmt(Math.abs(n),3)+' 秒':duration(Math.round(Math.abs(n)*1000)))
  const precision=key==='hit'?2:key==='cost'?6:key==='pace'?1:0
  const value=delta?signed(n,fmt,precision):precision?fmt(n,precision):whole(n)
  return key==='hit'?value+(delta?' 个百分点':'%'):key==='cost'?'$'+value:value
}

export function comparisonView(model,ui){
  const {sides,rows,roles,main,metric}=model
  const {whole,fmt,html,tabs,action}=ui
  const missing=sides.some(g=>g.missing||!g.total.count)
  const comparisonText=main.delta===null?'暂无可比数据':main.delta===0?'两次用量相同':
    (main.delta>0?'多用 ':'少用 ')+whole(Math.abs(main.delta))+' Token'
  const pct=main.relative===null?'':signed(main.relative,fmt,2)+'%'
  const max=Math.max(1,...sides.map(g=>g.total[metric]))
  const bar=(g,i)=>`<div class="pair-bar"><small>${i?'对照':'本次'}</small>
    <div>${g.roles.map((r,k)=>`<i class="role-${k}" style="width:${r[metric]*100/max}%" title="${names[k]} ${whole(r[metric])}"></i>`).join('')}</div>
    <b>${g.total.count?whole(g.total[metric]):'—'}</b></div>`
  const summary=`<div class="pair-hero">
    <div class="pair-head"><div><small>${main.title} · 相较对照</small>
    <strong>${html(comparisonText)} <em>${html(pct)}</em></strong></div>
    ${tabs('pair-metric',[['total','含缓存'],['net','去缓存']],metric)}</div>
    ${sides.map(bar).join('')}
    <div class="pair-roles">${roles.map((r,i)=>`<span><i class="role-${i}"></i>${names[i]} <b>${html(display(r,r.delta,ui,true))}</b></span>`).join('')}</div>
  </div>`
  const header=`<thead><tr><th>指标</th><th>本次</th><th>对照</th><th>差值</th><th>变化</th></tr></thead>`
  const cells=rows.map(r=>`<tr data-value="${r.key}" class="${r.key===metric?'chosen':''}"><td>${r.title}</td><td>${html(display(r,r.x,ui))}</td>
    <td>${html(display(r,r.y,ui))}</td><td>${html(display(r,r.delta,ui,true))}</td>
    <td>${r.relative===null?'—':html(signed(r.relative,fmt,2))+'%'}</td></tr>`).join('')
  return (missing?'<div class="notice">至少一次计量没有匹配记录。请检查锁定的对话和筛选条件，暂不计算差值。</div>':'')+
    summary+`<div class="scroll"><table class="pair-table">${header}<tbody>${cells}</tbody></table></div>
    <p class="note">对照值为零时不计算变化率。时长不足一分钟时不折算速率。费用仅在用量全部定价时参与比较。</p>
    <div class="form-actions">${action('pair-open','查看本次明细','clock')}${missing?'':action('pair-export','导出对比 CSV','export','primary')}</div>`
}

export function pairOptions(timers,other,focusName){
  return timers.filter(([start,end])=>end&&start!==other).map(([start,end,ref])=>
    [start,interval({start,end},true)+' · '+focusName(ref)])
}
export function comparisonCsv(model,scopeText){
  const [a,b]=model.sides
  const num=v=>v===null?'':Number(v.toFixed(8))
  return [
    ['指标','单位','本次','对照','差值','变化 (%)'],
    ['对话范围','',a.name,b.name,'',''],
    ['附加筛选','',scopeText,scopeText,'',''],
    ['起始时间','',stamp(a.bounds.start),stamp(b.bounds.start),'',''],
    ['结束时间（不含）','',stamp(a.bounds.end),stamp(b.bounds.end),'',''],
    ...[...model.rows,...model.roles].map(r=>[r.title,r.unit,num(r.x),num(r.y),num(r.delta),num(r.relative)])
  ]
}
