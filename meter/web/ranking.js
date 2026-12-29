import {shift} from './stats.js'
import {stamp} from './live.js'

const fields=[['total','总 Token'],['net','去缓存'],['fresh','未缓存输入'],['output','输出'],['reason','推理输出']]
const groups=[1,10,50]
const valueName=key=>fields.find(([k])=>k===key)[1]
const stale='本机记录已变化，请刷新后重试'

export function record([fid,seq,ms,model,input,cache,output,reason,total,written,win]){
  const fresh=Math.max(0,input-cache)
  return {fid,seq,ms,model,input,cache,output,reason,total,written,win,fresh,net:fresh+output,
    hit:input?100*cache/input:null}
}

export function requestFor(data,a,f,settings){
  const {metric,minimum,hit,top,page}=settings
  const req={version:data.version,from:a.from,until:shift(a.to,1),model:f.model,
    metric,minimum,hit,top,page}
  // The existing analysis has already resolved project, role and archive
  // status. Only numeric ids need to travel to the local service.
  if(f.project||f.kind!==''||f.archive!=='')req.ids=Array.from(a.bySession.keys())
  return req
}

export function exportRanking(items,offset,data,kinds,metric){
  const rows=[['排名','排序指标','时间','项目','来源','会话','会话 ID','模型','总 Token','去缓存用量',
    '输入','未缓存输入','缓存输入','缓存命中率 (%)','输出','推理输出','缓存写入','模型上下文窗口']]
  const aliases=new Map()
  for(const item of items){
    const r=record(item),s=data.sessions[r.fid],project=data.projects[s.project]
    if(!aliases.has(r.model))aliases.set(r.model,'模型 '+(aliases.size+1))
    rows.push([++offset,valueName(metric),stamp(r.ms),data.private?'项目 '+(s.project+1):project.name,
      kinds[s.kind],data.private?'会话 '+s.id:s.title,data.private?'':s.key,
      data.private?aliases.get(r.model):r.model,r.total,r.net,r.input,r.fresh,r.cache,
      r.hit===null?'':Number(r.hit.toFixed(4)),r.output,r.reason,r.written,r.win])
  }
  return rows
}

export class RankingPage{
  constructor(ui){
    this.ui=ui
    this.metric='total'
    this.rev=0
    this.reset()
  }
  reset(){
    this.rev++
    this.snapshot=null
    this.minimum=0
    this.hit=null
    this.page=0
    this.top=100
    this.scope=''
  }
  controls(){
    const {tabs,action,whole}=this.ui
    const filters=[this.minimum?valueName(this.metric)+' ≥ '+whole(this.minimum):'',
      this.hit===null?'':'命中率 ≤ '+this.hit+'%'].filter(Boolean)
    return `<div class="panel-head singles-controls"><h2>用量分布</h2>
      ${tabs('single-field',fields,this.metric)}
      ${action('single-filter','筛选记录','filter',filters.length?'active':'')}</div>
      ${filters.length?`<div class="chips">${filters.map(s=>'<span>'+s+'</span>').join('')}${action('single-clear','清除条件','close','link')}</div>`:''}`
  }
  async mount(view,data,a,f){
    const {api,action,html}=this.ui,rev=++this.rev
    const key=JSON.stringify([a.from,a.to,f.project,f.model,f.kind,f.archive])
    if(this.scope!==key){this.page=0;this.scope=key}
    const req=requestFor(data,a,f,this)
    const previous=this.snapshot
    this.snapshot=null
    const empty=(title,body,button)=>`<div class="empty singles-empty" role="status"><h2>${html(title)}</h2>
      <p>${html(body)}</p>${button||''}</div>`
    const panel=body=>`<section class="panel singles-stats">${this.controls()}${body}</section>`
    if(!a.total.count){
      view.innerHTML=panel(empty('所选范围暂无记录','换一个日期或清除顶部筛选。',action('reset','查看全部记录','calendar')))
      return
    }
    const left=view.querySelector('.singles-table .scroll')?.scrollLeft||0
    if(!previous||previous.data.private!==data.private){
      view.innerHTML=panel(empty('正在按单次用量排序','仅在本机读取已索引的记录。'))
    }else view.querySelector('.singles-table')?.setAttribute('aria-busy','true')
    try{
      const result=await api('ranking',req)
      if(this.rev!==rev)return
      if(result.changed)throw Error(stale)
      const {summary:s,items,page}=result
      if(!this.minimum&&this.hit===null&&s.count!==a.total.count)throw Error(stale)
      if(!s.count){
        view.innerHTML=panel(empty('没有符合条件的记录','降低最低用量或放宽缓存命中率限制。',action('single-clear','清除记录条件','filter')))
        return
      }
      if(items.some(r=>!data.sessions[r[0]]))throw Error(stale)
      this.page=req.page=page
      const snapshot={data,req,result}
      view.innerHTML=panel(this.summary(s))+this.table(snapshot)
      view.querySelector('.scroll').scrollLeft=left
      this.snapshot=snapshot
    }catch(err){
      if(this.rev===rev)view.innerHTML=panel(empty('读取单次用量失败',err.message,action('retry','刷新重试','sync')))
    }
  }
  summary(s){
    const {whole,percent,track}=this.ui
    const stat=(label,v)=>`<div><small>${label}</small><b>${whole(v)}</b></div>`
    return `<div class="singles-grid">
      <div class="singles-numbers">
        <small>${valueName(this.metric)} 合计 · ${whole(s.count)} 条记录</small>
        <strong>${whole(s.amount)}</strong>
        <div>${stat('单次中位数',s.median)}${stat('90% 分位数',s.p90)}${stat('单次最高',s.maximum)}</div>
      </div>
      <div class="singles-bands">
        <div><b>用量集中度</b><small>按用量从高到低累计</small></div>
        ${groups.map((p,i)=>{
          const g=s.bands[p],v=s.amount?100*g.amount/s.amount:0
          return `<button data-action="single-top" data-key="${p}" aria-pressed="${this.top===p}" title="查看前 ${whole(g.count)} 条，共 ${whole(g.amount)} Token">
            <b>前 ${p}%</b><small>${whole(g.count)} 条</small>${track(v,['var(--accent)','#18ad96','#8e73db'][i])}
            <strong>${s.amount?percent(v):'—'}</strong></button>`
        }).join('')}
      </div></div>`
  }
  table({data,result,req}){
    const {whole,html,kinds,tabs,pager,icon,percent,track,action}=this.ui
    const {summary:s,count,items,page,size}=result
    const amount=req.top===100?s.amount:s.bands[req.top].amount
    const extras=['total','fresh','output','reason'].filter(k=>k!==req.metric).slice(0,3)
    return `<section class="panel singles-table">
      <div class="panel-head">
        <h2>逐次排行 <small>${whole(count)} 条 · ${whole(amount)} Token</small></h2>
        <div class="tools">
          ${count>size?action('single-jump','定位名次','search','link'):''}
          ${tabs('single-top',[[100,'全部'],...groups.map(p=>[p,'前 '+p+'%'])],req.top)}
        </div>
      </div>
      <div class="scroll"><table>
        <thead><tr><th>会话与来源</th><th>时间与模型</th><th aria-sort="descending">${valueName(req.metric)} ↓</th>
        ${extras.map(k=>'<th>'+valueName(k)+'</th>').join('')}<th>缓存命中率</th><th></th></tr></thead>
        <tbody>${items.map((item,i)=>{
          const r=record(item),session=data.sessions[r.fid],n=page*size+i+1
          const sub=kinds[session.kind]+' · '+data.projects[session.project].label
          const time=stamp(r.ms)
          return `<tr data-action="single-open" data-key="${n}">
            <td><button class="row-title" title="${html(session.title+' · '+sub)}"><span class="single-rank">${n}</span>
              <span><b>${html(session.title)}</b><small>${html(sub)}</small></span></button></td>
            <td title="${time}">${time.slice(5,19)}<small>${html(r.model)}</small></td>
            <td class="single-score"><b>${whole(r[req.metric])}</b>${track(s.maximum?100*r[req.metric]/s.maximum:0)}</td>
            ${extras.map(k=>'<td>'+whole(r[k])+'</td>').join('')}
            <td>${r.hit===null?'—':percent(r.hit)}</td><td>${icon('right',15)}</td></tr>`
        }).join('')}</tbody></table></div>
      ${pager(page,count,size,'single-page')}
      <p class="note">点击记录可看同一会话前后的用量。前 1%、10%、50% 按记录数向上取整，分位数取对应名次的实际用量。</p>
    </section>`
  }

  filter(){
    const {form}=this.ui
    form('筛选记录',`<label>单次${valueName(this.metric)}至少达到
        <input id="single-min" name="minimum" type="number" min="0" max="9007199254740991" step="1" value="${this.minimum||''}" placeholder="不限"></label>
      <label>缓存命中率不高于（%）
        <input id="single-hit" name="hit" type="number" min="0" max="100" step="1" value="${this.hit??''}" placeholder="不限"></label>
      <p class="note">填写命中率后，只保留有输入的记录。切换统计指标会清除最低用量条件。</p>`,
      fd=>{
        this.minimum=Number(fd.get('minimum'))
        this.hit=fd.get('hit')===''?null:Number(fd.get('hit'))
        this.page=0;this.top=100;this.ui.render()
      },'','应用筛选')
  }
  jump(){
    if(!this.snapshot)return
    const {count,size}=this.snapshot.result
    const {form,whole,render}=this.ui
    form('定位名次',`<label>输入名次（1 至 ${whole(count)}）
      <input autofocus required type="number" name="rank" min="1" max="${count}" step="1" inputmode="numeric"></label>
      <p class="note">按当前筛选和排序定位，名次可能随新记录变化。</p>`,
      fd=>{
        const rank=Number(fd.get('rank'))
        this.page=Math.floor((rank-1)/size)
        render().then(()=>{
          const row=document.querySelector(`.singles-table tr[data-key="${rank}"]`)
          if(!row)return
          row.classList.add('single-target')
          row.scrollIntoView({block:'center'})
          row.querySelector('button').focus({preventScroll:true})
        })
      },'','定位')
  }
  async command(id,key){
    if(id==='single-filter')return this.filter()
    if(id==='single-jump')return this.jump()
    if(id==='single-open')return this.open(+key)
    if(id==='single-page'){
      this.page=+key
      await this.ui.render()
      document.querySelector('.singles-table')?.scrollIntoView({block:'start'})
      return
    }
    if(id==='single-top')this.top=+key
    if(id==='single-clear'){this.minimum=0;this.hit=null;this.top=100}
    if(id==='single-field'&&this.metric!==key){this.metric=key;this.minimum=0;this.top=100}
    this.page=0
    return this.ui.render()
  }
  async open(rank){
    const snapshot=this.snapshot
    if(!snapshot)return
    const {data,result,req}=snapshot
    const {modal,dialog,whole,html,percent,kinds,api,strip,track,action}=this.ui
    const row=result.items[rank-1-result.size*result.page]
    if(!row)return
    const r=record(row),s=data.sessions[r.fid]
    const hit=v=>v.hit===null?'—':percent(v.hit)
    const label=valueName(req.metric)
    const secondary=req.metric==='output'?'total':'output'
    const header=`<div class="detail-meta"><h3>${html(s.title)}</h3>
      <p>${stamp(r.ms)} · ${html(r.model)} · ${kinds[s.kind]} · ${html(data.projects[s.project].label)}</p></div>
      ${strip([['总 Token',whole(r.total),'输入 '+whole(r.input)],['去缓存用量',whole(r.net),'未缓存输入 '+whole(r.fresh)],
        ['缓存命中率',hit(r),'缓存输入 '+whole(r.cache)],['输出',whole(r.output),'含推理输出 '+whole(r.reason)]])}`
    modal('单次用量 · 第 '+whole(rank)+' 名',header+`<div id="single-context" role="status">正在读取相邻记录…</div>
      <p class="note">同一会话中按时间排列的前后各三条记录，沿用日期和模型筛选，忽略最低用量和命中率条件。横条按${label}计算。</p>
      <div class="form-actions">${action('chat','查看所属对话','threads','',s.chat)}${action('detail','查看会话明细','chat','primary',s.id)}</div>`,
      'drawer single-detail')
    const panel=dialog.querySelector('#single-context')
    try{
      const nearby=await api('ranking',{...req,rank})
      if(!panel.isConnected||!dialog.open||this.snapshot!==snapshot)return
      if(nearby.changed)throw Error(stale)
      const items=nearby.items.map(record),max=Math.max(...items.map(v=>v[req.metric]))
      if(!items.some(v=>v.fid===r.fid&&v.seq===r.seq&&v.ms===r.ms))throw Error(stale)
      panel.innerHTML=`<h3>相邻记录</h3><div class="scroll"><table>
        <thead><tr><th>记录时间</th><th>模型</th><th>${label}</th><th>输入</th><th>缓存命中率</th><th>${valueName(secondary)}</th></tr></thead>
        <tbody>${items.map(v=>{
          const focus=v.seq===r.seq
          return `<tr class="${focus?'single-current':''}"><td>${stamp(v.ms)}${focus?' · 当前':''}</td>
            <td>${html(v.model)}</td><td>${whole(v[req.metric])}${track(max?v[req.metric]*100/max:0,focus?'var(--accent)':'var(--muted)')}</td>
            <td>${whole(v.input)}</td><td>${hit(v)}</td><td>${whole(v[secondary])}</td></tr>`
        }).join('')}</tbody></table></div>`
    }catch(err){if(panel.isConnected)panel.textContent=err.message}
  }
  export(){
    const snapshot=this.snapshot
    if(!snapshot)return
    const {data,result,req}=snapshot
    const {form,select,whole,api,dialog,download,kinds}=this.ui
    const options=[['page','当前页 · '+whole(result.items.length)+' 条']]
    for(const n of [100,1000,10000]){
      if(n>=result.count){options.push([result.count,'全部匹配 · '+whole(result.count)+' 条']);break}
      options.push([n,'前 '+whole(n)+' 条'])
    }
    form('导出逐次排行',`<p>${valueName(req.metric)}降序 · 共 ${whole(result.count)} 条</p>
      <label>导出范围${select('single-count','导出范围',options,options.at(-1)[0])}</label>
      <label>文件格式${select('format','文件格式',[['csv','CSV · Excel 兼容'],['json','JSON']],'csv')}</label>
      <p class="note">沿用当前筛选和排名，每次最多导出 10,000 条。${data.private?'导出时会隐藏项目路径、会话标题、原始 ID 和模型名。':'含项目路径、会话名称、ID 和模型名称。分享前建议开启隐私模式。'}</p>`,async()=>{
        const limit=dialog.querySelector('#single-count'),format=dialog.querySelector('#format').value
        const pageOnly=limit.value==='page'
        const amount=pageOnly?result.items.length:Number(limit.value)
        const page=pageOnly?req.page:0,offset=page*result.size
        const exported=await api('ranking',{...req,page,limit:amount})
        if(!limit.isConnected||!dialog.open)return
        if(this.snapshot!==snapshot)throw Error(stale)
        if(exported.changed||exported.count!==result.count||exported.items.length!==amount)throw Error(stale)
        download(exportRanking(exported.items,offset,data,kinds,req.metric),format,
          'ranking-'+req.metric+'-'+(offset+1)+'-'+(offset+amount),{from:req.from,to:shift(req.until,-1),hour:null})
      },'','导出文件')
  }
}
