import {analyze,blank,credit,decodeRow,iso,pad} from './stats.js'

export const windows=[['m5','近 5 分钟'],['m15','近 15 分钟'],['m60','近 1 小时'],['m300','近 5 小时']]
export const livePageSize=12
export const activeTimer=timers=>timers[0]?.[1]===0?timers[0][0]:0
export const duration=ms=>{
  const s=Math.max(0,Math.floor(ms/1000))
  return pad(Math.floor(s/3600))+':'+pad(Math.floor(s/60)%60)+':'+pad(s%60)
}
export function clock(ms,precise=false){
  const d=new Date(ms)
  return pad(d.getHours())+':'+pad(d.getMinutes())+':'+pad(d.getSeconds())+
    (precise?'.'+String(d.getMilliseconds()).padStart(3,'0'):'')
}
export const stamp=ms=>iso(new Date(ms))+' '+clock(ms,true)
export function interval({start,end},full=false){
  const first=iso(new Date(start)),last=iso(new Date(end))
  const day=full||first!==iso()||first!==last?first+' ':''
  const ms=end-start<1000
  return day+clock(start,ms)+' – '+(first!==last?last+' ':'')+clock(end,ms)
}

export function decodeActivity(raw,data){
  const indices=new Map(data.models.map((m,i)=>[m,i]))
  const rows=[]
  for(const [fid,bucket,model,...values] of raw.rows){
    if(!data.sessions[fid]||!indices.has(model))return null
    const dt=new Date(values[8])
    const row=decodeRow(data,[fid,0,indices.get(model),...values],iso(dt),dt.getHours(),(dt.getDay()+6)%7)
    rows.push({...row,bucket})
  }
  return {...raw,rows}
}

export function liveReport(snapshot,data,filters,prefs){
  const {start,end,step,rows}=snapshot
  const f={...filters,range:'custom',from:iso(new Date(start)),to:iso(new Date(end-1)),hour:null,compareFrom:''}
  const all=analyze({...data,rows},f,prefs)
  const focus=filters.chatRef?data.byRef.get(filters.chatRef):null
  // A removed chat must never silently broaden a saved task to all chats.
  const result=filters.chatRef?analyze({...data,rows:all.rows.filter(r=>r.chat===focus?.id)},f,prefs):all
  result.missing=!!filters.chatRef&&!focus
  result.focus=focus
  result.excluded=all.total.total-result.total.total
  result.bounds={start,end}
  const series=Array.from({length:Math.ceil((end-start)/step)},(_,i)=>{
    const lo=start+i*step
    return {...blank(i),bounds:{start:lo,end:Math.min(lo+step,end)}}
  })
  for(const r of result.rows){
    const m=data.models[r.mi]
    credit(series[r.bucket],r,Object.hasOwn(prefs.rates,m)?prefs.rates[m]:null)
  }
  result.series=series
  return result
}

export function sliceOf(a,key){
  const g=a.series[key]
  return {...g.bounds,step:g.bounds.end-g.bounds.start,
          rows:a.rows.filter(r=>r.bucket===key).map(r=>({...r,bucket:0}))}
}

export function liveRanges(selected,timers,{action,select,focusName}){
  const choices=timers.map(([start,stop,ref])=>[String(start),
    (stop?'':'计量中 · ')+iso(new Date(start)).slice(5).replace('-','/')+' '+clock(start)+(stop?' · '+duration(stop-start):'')+
    (ref?' · '+focusName(ref):'')])
  return `<div class="ranges live-ranges">${windows.map(([key,name])=>action('live-range',name,'',selected===key?'on':'',key)).join('')}</div>
    ${choices.length?select('live-history','查看计量记录',[['','计量记录'],...choices],selected,/^\d+$/.test(selected)?'active':''):''}`
}

function stepLabel(ms){
  return ms%3600000===0?ms/3600000+' 小时':ms%60000===0?ms/60000+' 分钟':ms/1000+' 秒'
}
export function pointText(g,measure,whole){
  return interval(g.bounds)+' · '+whole(g[measure])+' Token · '+whole(g.count)+' 条记录'
}

export function liveView(a,state,ui){
  const {timers,selected,issue,measure,prefs,sort,type,page,pending,finishing}=state
  const {icon,select,action,tabs,label,num,whole,table,pager,html,refreshOptions,focusName}=ui
  const running=activeTimer(timers),isCurrent=running&&String(running)===selected
  const period=windows.find(([key])=>key===selected)?.[1]||(isCurrent?'本次计量':'计量记录')
  const elapsed=duration(a.bounds.end-a.bounds.start)
  const total=a.total
  const rate=total[measure]*60000/(a.bounds.end-a.bounds.start)
  const pace=a.bounds.end-a.bounds.start>=60000?'平均 '+num(Math.round(rate),true)+' Token / 分钟':'未满 1 分钟'
  const stop=`<button class="stop-timer" data-action="meter-stop"><i></i>结束计量</button>`
  const saved=timers.filter(r=>r[1])
  const limited=a.focus||a.missing
  const context=limited?`<div class="focus-band${a.missing?' missing':''}">
      ${icon('threads',17)}<strong>${a.missing?'原对话已不在当前索引中':html(focusName(a.focus.ref))}</strong>
      <small>${a.missing?'已暂停显示这段用量':`仅此对话 · 已排除其他对话的 ${whole(a.excluded)} Token`}</small>
      <span>${pending?'':action('focus-pick','更换','','link')}${action('focus-set','解除锁定','','link')}</span>
    </div>`:isCurrent||period==='计量记录'?'<small class="live-scope">包含同时运行的其他对话。选择「锁定对话」可单独统计一项任务。</small>':''
  const title=`<div class="live-head"><div>
      <h2>${isCurrent?'<i class="dot"></i> ':''}${period}</h2>
      <span>${interval(a.bounds)}</span>${period==='计量记录'?`<b>${elapsed}</b>`:''}
    </div>
    <div class="timer-controls">
      ${saved.length>=2?action('measure-compare','对比计量','layers'):''}
      ${limited||pending?'':action('focus-pick','锁定对话','threads')}
      ${running?`<button class="link" data-action="live-range" data-key="${running}" title="查看本次计量">${icon('clock',15)} 计量中 <b id="elapsed">${duration(Date.now()-running)}</b></button>`:''}
      ${issue?'':running?stop:a.missing?'':action('meter-start','开始计量','clock','primary')}
    </div></div>
    ${context}`
  const stats=[['total','总 Token',whole(total.count)+' 条记录'],['net','去缓存用量','未缓存输入 '+num(total.fresh,true)],
      ['output','输出 Token','推理输出 '+num(total.reason,true)],['hit','缓存命中率','缓存输入 '+num(total.cache,true)]]
  const cards=`<div class="live-stats">${stats.map(([k,name,note])=>`<div><small>${name}</small>
    <strong class="${prefs.unit==='full'&&total[k]>=1e7?'wide':''}">${k==='hit'&&!total.input?'—':label(total,k)}</strong><small>${note}</small></div>`).join('')}</div>`
    + (total.priced?`<div class="live-price">估算费用 ${label(total,'cost')}${total.priced<total.total?'　* 只计算已定价的 '+whole(total.priced)+' Token':''}</div>`:'')
  const keys=measure==='net'?['fresh','output']:['cache','fresh','output']
  const titles={cache:'缓存输入',fresh:'未缓存输入',output:'输出'}
  const peak=a.series.reduce((best,g)=>g[measure]>best[measure]?g:best)
  const max=Math.max(1,peak[measure])
  const bar=g=>{
    const text=pointText(g,measure,whole)
    const h=Math.max(0,g[measure]/max*100)
    const sum=keys.reduce((s,k)=>s+g[k],0)
    return `<button class="live-column" data-action="live-point" data-key="${g.key}" aria-label="${text}" ${!g.count?'disabled':''}>
      <span style="height:${h}%" class="${h?'filled':''}">${keys.map(k=>`<i class="ink-${k}" style="height:${sum?100*g[k]/sum:0}%"></i>`).join('')}</span>
    </button>`
  }
  const start=a.bounds.start,end=a.bounds.end,step=a.series[0].bounds.end-start
  const ticks=new Set([0,.25,.5,.75,1].map(f=>Math.min(a.series.length,Math.round(a.series.length*f))))
  const tick=t=>end-start>86400000?iso(new Date(t)).slice(5).replace('-','/')+' '+clock(t).slice(0,5):
     step>=60000?clock(t).slice(0,5):clock(t)
  const points=end-start>=4*step?[...ticks]:[0,a.series.length]
  const chart=`<section class="panel live-trend">
    <div class="panel-head"><h2>分时用量</h2><div class="tools">
      ${tabs('live-measure',[['total','含缓存'],['net','去缓存']],measure)}
      <small class="refresh-label">自动刷新</small>
      ${select('refresh','全局自动刷新间隔',refreshOptions,prefs.refresh)}
    </div></div>
    <div class="live-caption">
      <div>${keys.map(k=>`<span><i class="ink-${k}"></i>${titles[k]}</span>`).join('')}</div>
      <strong>${pace}</strong><small>每格 ${stepLabel(state.step)}</small>
    </div>
    <div class="live-plot">
      ${[0,.5,1].map(v=>`<div class="gridline" style="bottom:${v*100}%"><span>${v&&!peak[measure]?'':num(Math.round(peak[measure]*v),true)}</span></div>`).join('')}
      ${!total.count?'<small class="live-wait">等待匹配的用量记录</small>':''}
      <div class="live-bars">${a.series.map(bar).join('')}</div>
      <div class="live-axis">${points.map(i=>`<small style="left:${100*i/a.series.length}%">${tick(i===a.series.length?end:start+i*step)}</small>`).join('')}</div>
    </div>
    <div class="live-footer"><span id="live-caption">${total.count?'点击柱形，查看该时段的会话':'当前时段没有匹配的用量'}</span>
      ${total.count?action('live-point','峰值 '+num(peak[measure],true)+' · '+clock(peak.bounds.start)+' '+icon('right',13),'','link',peak.key):''}</div>
    </section>`
  const groups=[['chats','对话'],['sessions','会话'],['projects','项目'],['models','模型']].filter(([k])=>k!=='chats'||!pending)
  const list=[...a[type]].sort((x,y)=>y[sort]-x[sort]||y.total-x.total)
  const offset=page*livePageSize
  const recent=`<section class="panel live-list">
      <div class="panel-head">${tabs('live-type',groups,type)}
        ${select('live-sort','用量排序',[['end','最近活动'],['total','总量最高'],['net','去缓存最高'],['output','输出最高']],sort)}
      </div>
      ${list.length?table(list.slice(offset,offset+livePageSize),type,true)+pager(page,list.length,livePageSize,'list-page'):
        `<div class="live-empty">${icon('clock',25)}<b>这段时间没有匹配的记录</b>
        <p>可切换时间范围或清除筛选。新响应写入本机日志并完成索引后才会出现。</p></div>`}
    </section>`
  return `<section class="panel live-top">${title}${a.missing?'':cards}</section>
    ${issue?`<div class="notice">${html(issue)}</div>`:''}
    ${finishing?'<div class="notice cool">正在核对结束前的日志，完成后将自动更新。</div>':''}
    ${a.missing?'':chart+recent}<small class="live-note">保留最近 20 次计量的起止时间和对话范围。完成两次后可对比。项目、模型及来源筛选仅影响当前查看。刷新间隔对所有页面生效。</small>`
}
