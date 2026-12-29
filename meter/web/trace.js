import {changes,iso,pad,summarize} from './stats.js'

export const traceTypes={chats:'对话',projects:'项目',models:'模型',roles:'来源'}
export const traceMetrics=['total','net','input','fresh','cache','output','reason','count','hit','active']
export const spanLabel=(from,to,hour=null)=>from!==to?from+' 至 '+to:
  hour===null?from:from+' '+pad(hour)+':00 – '+pad(hour)+':59'
export const tracePageSize=15

export function traceReport(a,data,{type,field,query,sort,kinds}){
  const comparable=a.prior>=data.first
  const search=query.toLowerCase().trim()
  const all=changes(a,type,field,comparable)
  for(const g of all){
    if(type==='projects'){
      const p=data.projects[g.key]
      g.name=p.label;g.note=p.name
    }else if(type==='models'){
      g.name=data.models[g.key]
    }else if(type==='roles'){
      g.name=kinds[g.key]
    }else{
      const chat=data.chats[g.key]
      g.name=chat.title||`${chat.resolved?'对话':'未找到主会话'} · ${chat.key.slice(-8)}`
      g.id=chat.key
      g.note=[...g.projects].map(i=>data.projects[i].label).join(' / ')
    }
    g.note??=g.projects.size+' 个项目'
    g.match=!search||[g.name,g.id,g.note,...[...g.projects].map(i=>data.projects[i].name),
      ...(type==='chats'?[...g.ids].map(id=>data.sessions[id].key):[])].join(' ').toLowerCase().includes(search)
  }
  const rows=all.filter(g=>g.match)
  const score=g=>!comparable||sort==='volume'?g.current??-1:g.delta===null?-Infinity:
        sort==='impact'?Math.abs(g.delta):sort==='down'?-g.delta:g.delta
  rows.sort((x,y)=>score(y)-score(x)||y.current-x.current||x.key-y.key)
  const hit=field==='hit'
  const {total,peak}=search?summarize(a.rows,type,rows):
    {total:a.total,peak:a.rows.find(g=>g.peak===a.total.peak)}
  const prev=search&&comparable?summarize(a.lastRows,type,rows).total:a.prev
  const current=hit&&!total.input?null:total[field]
  const previous=!comparable||hit&&!prev.input?null:prev[field]
  const delta=current===null||previous===null?null:current-previous
  return {rows,allCount:all.length,type,field,hit,comparable,current,previous,delta,total,prev,peak,
          from:spanLabel(a.from,a.to,a.hour),prior:spanLabel(a.prior,a.priorEnd,a.hour)}
}

export function traceExport(result,metrics){
  const {rows,type,field,from,prior,hit,comparable}=result
  const name=traceTypes[type]
  const precision=n=>n===null?'':Number(n.toFixed(4))
  return [[name,...type==='chats'?['对话 ID']:[],...type==='projects'?['项目路径']:[],
    '本期时段','对比时段','指标','本期用量','对比用量',hit?'增减 (pp)':'增减','变化率 (%)','本期记录数','对比记录数'],
    ...rows.map(g=>[g.name,...type==='chats'?[g.id]:[],...type==='projects'?[g.note]:[],
      from,comparable?prior:'',metrics[field],precision(g.current),precision(g.previous),precision(g.delta),
      !hit&&g.previous>0?precision(100*g.delta/g.previous):'',g.nowCount,comparable?g.oldCount:''])]
}

export function traceView(r,a,opts,ui){
  const {html,num,fmt,whole,icon,action,select,tabs,pager,metrics}=ui
  const {type,field,rows,hit,current,previous,delta,comparable}=r
  const {query,page,sort,custom,focused,first,index,count}=opts
  const size=tracePageSize
  const show=(n,full=false)=>n===null?'—':hit?fmt(n,full?4:2)+'%':full?whole(n):num(n)
  const signed=(n,full=false)=>n===null?'—':(n>0?'+':n<0?'−':'')+
    (hit?fmt(Math.abs(n),full?4:2)+' pp':show(Math.abs(n),full))
  const changeRate=(n,base)=>n===null||hit?'':base===0?n>0?'新增':'':(n>0?'+':'')+fmt(100*n/base,1)+'%'
  const tone=n=>n>0?'higher':n<0?'lower':''
  const peak=rows.reduce((max,g)=>Math.max(max,Math.abs(g.delta||0)),0)
  const maxValue=Math.max(current||0,previous||0,1)
  const parts=field==='total'?['cache','fresh','output']:field==='net'?['fresh','output']:
              field==='input'?['cache','fresh']:[field]
  const tones={cache:'#555bea',fresh:'#14b89a',output:'#ef9843'}
  const color=k=>parts.length===1?'var(--accent)':tones[k]
  function bar(title,group,value,period){
    return `<div class="trace-bar"><span title="${period}">${title}</span><div>
      ${value!==null?parts.map(k=>`<i style="width:${100*group[k]/maxValue}%;background:${color(k)}" title="${metrics[k]} · ${show(group[k],true)}"></i>`).join(''):''}
      </div><b title="${show(value,true)}">${show(value)}</b></div>`
  }
  const main=`<section class="panel trace-summary">
    <div class="panel-head"><div class="trace-heading"><a class="link" href="#overview">${icon('home',15)} 返回总览</a>
      <h2>${query.trim()?'搜索结果':focused?'所选时段':'所选区间'}</h2>
      ${focused&&count>1?`<div class="trace-arrows">
        <button data-action="trace-neighbor" data-key="-1" title="上一时段" aria-label="上一时段" ${index<1?'disabled':''}>${icon('right',14)}</button>
        <button data-action="trace-neighbor" data-key="1" title="下一时段" aria-label="下一时段" ${index+1>=count?'disabled':''}>${icon('right',14)}</button>
      </div>`:''}</div>
      <div class="tools">${select('trace-metric','追踪指标',traceMetrics.map(k=>[k,metrics[k]]),field)}
      ${action('trace-base',custom?'更换对比期':'选择对比期','calendar',custom?'active':'')}
      ${custom?action('trace-default','恢复上期','','link'):''}</div></div>
    <div class="trace-body">
      <div class="trace-numbers"><span>本期${metrics[field]}</span>
        <strong title="${show(current,true)}">${show(current)}</strong>
        <div class="trace-delta ${tone(delta)}" title="${signed(delta,true)}">
          ${comparable?`<b>${signed(delta)}</b> ${changeRate(delta,previous)} <small>较${custom?'对比期':'上期'}</small>`:'<small>可用历史不足</small>'}
        </div>
      </div>
      <div class="trace-bars">${bar('本期',r.total,current,r.from)}
        ${comparable?bar('对比',r.prev,previous,r.prior):''}
        <div class="trace-legend">${parts.map(k=>`<span><i style="background:${color(k)}"></i>${metrics[k]}</span>`).join('')}</div>
      </div>
    </div>
    <div class="trace-dates"><span>本期 <b>${r.from}</b></span>
      ${comparable?`<span>对比 <b>${r.prior}</b></span>`:`<span>最早记录在 ${first}，暂不计算增减。</span>`}
      ${a.to===iso()?'<small>今天的用量仍在累积</small>':''}
    </div></section>`
  const order=comparable?[['impact','变化最大'],['up','增加最多'],['down','减少最多'],['volume','本期最高']]:[['volume','本期最高']]
  const start=page*size
  function inspect(g,old=false){
    const n=old?g.previous:g.current
    const val=show(n)
    const has=old?g.oldCount:g.nowCount
    if(!has)return `<span class="unavailable">${val}</span>`
    return `<button class="link trace-number" title="查看${old?'对比期':'本期'}明细 · ${show(n,true)}"
          data-action="${old?'inspect-old':'inspect'}" data-key="${g.key}">${val} ${icon('right',12)}</button>`
  }
  const list=rows.slice(start,start+size).map(g=>{
    const old=!g.nowCount
    const rate=changeRate(g.delta,g.previous)
    return `<tr>
      <td><button class="row-title" data-action="${old?'inspect-old':'inspect'}" data-key="${g.key}" title="${html(g.name+' · '+g.note)}">
        ${icon({projects:'folder',models:'box',chats:'threads',roles:'layers'}[type],17)}
        <span><b>${html(g.name)}</b><small>${html(g.note)} · ${whole(g.nowCount)} 条本期记录</small></span>
      </button></td>
      <td>${inspect(g)}</td>
      ${comparable?`<td>${inspect(g,true)}</td>
        <td class="delta-cell ${tone(g.delta)}"><div>
          <div class="balance" aria-hidden="true"><i style="width:${peak?49*Math.abs(g.delta)/peak:0}%"></i></div>
          <span title="${signed(g.delta,true)}">${signed(g.delta)}${rate?`<small>${rate}</small>`:''}</span>
        </div></td>`:''}
    </tr>`
  }).join('')
  return main+`<section class="panel data-table trace-table">
    <div class="panel-head">${tabs('trace-type',Object.entries(traceTypes),type)}
      <label class="search">${icon('search',16)}<input type="search" id="search" value="${html(query)}" aria-label="搜索${traceTypes[type]}" placeholder="搜索${traceTypes[type]}"></label>
      ${select('trace-sort','追踪排序',order,comparable?sort:'volume')}</div>
    <div class="trace-count"><b>${whole(rows.length)} ${type==='chats'?'组':'项'}</b>${query.trim()?' / 共 '+whole(r.allCount)+' 项':''}
      ${r.peak?action('trace-peak','单次总量峰值 '+whole(r.peak.peak)+' '+icon('right',12),'bolt','link'):''}
      <small>点击用量查看对应时段的明细</small></div>
    ${rows.length?`<div class="scroll"><table>
      <thead><tr><th>${traceTypes[type]}</th><th>本期</th>${comparable?'<th>对比期</th><th>增减</th>':''}</tr></thead>
      <tbody>${list}</tbody></table></div>${pager(page,rows.length,size,'list-page')}`:
      `<div class="empty"><p>${query.trim()?'没有匹配的记录':'这个范围没有用量记录'}</p>
      ${query.trim()?action('trace-reset-query','清除搜索'):action('reset','查看全部用量')}</div>`}
    <p class="note">${hit?'命中率按输入 Token 加权，差值以百分点（pp）表示。无输入时显示横线。':
      field==='active'?'会话按 ID 去重。同一会话使用多个模型时，会分别计入各模型。':
      comparable?'向右表示增加，向左表示减少。对比期用量为零时，增长标记为新增。':'只显示本期记录，可调整日期或选择对比期。'}</p>
  </section>`
}
