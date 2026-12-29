import {iso,date,analyze} from './stats.js'
import {cycles,reportPeriod,reportCuts,clippedReport,digest,integer,markdown} from './digest.js'
import {drawPoster,posterSize} from './poster.js'

export class Reports{
  constructor(ui){
    this.ui=ui
    this.mode='day'
    this.anchor=''
    this.basis='total'
    this.theme='light'
    this.revision=0
    this.reset()
  }
  reset(){
    this.names=false
    this.includeCost=false
    this.snapshot=null
    this.cache=null
    this.selected=null
    this.revision++
  }
  prepare(data,status){
    if(data.private){this.names=false;this.includeCost=false}
    this.period=reportPeriod(this.mode,this.anchor,new Date(status.updated||Date.now()),data.first)
    this.first=data.first
  }
  filters(f){
    const p=this.period
    return {...f,range:'custom',from:p.from,to:p.to,compareFrom:p.prior,compareUntil:p.priorEnd}
  }
  controls(){
    const {action,icon}=this.ui,p=this.period
    const button=(key,disable,name)=>`<button data-action="report-${key}" title="${name}" aria-label="${name}" ${disable?'disabled':''}>${icon('right',15)}</button>`
    return `<div class="ranges report-ranges">${Object.entries(cycles).map(([key,name])=>action('report-cycle',name,'',this.mode===key?'on':'',key)).join('')}</div>
      <div class="report-nav">${button('prev',p.from<=this.first,'上一期')}
        <input id="report-date" type="date" aria-label="选择报告所在日期" min="${this.first}" max="${p.today}" value="${this.anchor||p.today}">
        ${button('next',p.open,'下一期')}
        ${!p.open?action('report-current','回到本期','','link'):''}
      </div>`
  }
  async mount(view,data,a,filters,prefs,status){
    const rev=++this.revision,p=this.period
    const {action,html,api}=this.ui
    this.snapshot=null
    const note=(title,body,buttons='')=>{
      view.innerHTML=`<div class="panel empty report-empty"><h2>${html(title)}</h2><p>${html(body)}</p>${buttons}</div>`
    }
    if(!status.updated&&status.busy||status.linking||data.metrics.pending&&status.busy){
      return note('正在核对本机日志','索引和对话关联完成后自动生成报告。')
    }
    if(!data.rows.length)return note('暂无用量','请在设置里检查本机日志目录。',action('settings','查看数据源','db'))
    if(!a.rows.length)return this.empty(note)
    try{
      // Display changes reuse the same cut-off rows, but a different analysis
      // (filters, prices or index revision) always recomputes the selection.
      const reuse=this.selected?.analysis===a&&this.selected.cut===p.cut&&this.selected.baseCut===p.baseCut
      const cuts=reuse?[]:reportCuts(a,p)
      const key=[data.version,...cuts].join('/')
      if(cuts.length&&this.cache?.key!==key){
        note('正在核对同期用量','按响应时间计算两期的最后一个小时。')
        const params=new URLSearchParams({version:data.version})
        for(const cut of cuts)params.append('cut',cut)
        const result=await api('report-edges?'+params)
        if(this.revision!==rev)return
        if(result.changed)return note('用量刚刚发生变化','刷新后即可查看同一份索引生成的报告。',action('retry','刷新报告','sync'))
        this.cache={key,edges:result.edges}
      }
      const current=reuse?this.selected.current:clippedReport(data,a,p,prefs,cuts.length?this.cache.edges:{})
      this.selected={analysis:a,cut:p.cut,baseCut:p.baseCut,current}
      if(!current.total.count)return this.empty(note)
      const warning=status.error||status.failed||data.errors.length?'部分日志不可用，数据可能不完整':
        status.busy?'索引中，报告为当前已读取的部分':p.from<data.first?'本期早于最早记录，数据可能不完整':''
      const m=digest(current,data,p,filters,{...this,warning})
      view.innerHTML=this.layout(m,data.private,current.total)
      const canvas=view.querySelector('canvas')
      try{
        drawPoster(canvas,m,this.theme)
      }catch(err){
        canvas.hidden=true
        view.querySelector('[data-action=report-png]').disabled=true
        view.querySelector('.report-sheet').append(err.message)
      }
      this.snapshot={m,canvas,current}
    }catch(err){
      if(this.revision===rev)note('生成报告失败',err.message,action('retry','重新读取','sync'))
    }
  }
  empty(note){
    const {action}=this.ui
    return note('这段时间没有匹配记录','换一个日期或清除附加筛选，不会将缺失记录算成零。',action('report-clear','查看本期全部用量','calendar'))
  }
  layout(m,privateMode,t){
    const {action,tabs,html,icon}=this.ui
    const {period:p,metric,basis,prev,peak,total}=m
    const option=(id,label,checked,disabled)=>`<label class="report-option"><input id="report-${id}" type="checkbox" ${checked?'checked':''} ${disabled?'disabled':''}>${label}</label>`
    const description=`${p.title}，${p.period}，${metric} ${integer(total[basis])}，${m.change}`
    const available=t.priced>0&&t.priced===t.total
    const foot=privateMode?'隐私模式下锁定匿名报告。':m.names?'导出的文件会包含项目和模型名称。':'图片和文字都按用量排名编号，隐藏项目和模型名。'
    return `<div class="report-layout">
      <div class="report-sheet">
        <canvas role="img" aria-label="${html(description)}"></canvas>
      </div>
      <div class="report-side">
        <section class="panel report-settings">
          <div class="panel-head"><h2>报告设置</h2><small>${posterSize.join(' × ')} px</small></div>
          <div class="report-choice"><span>统计口径</span>${tabs('report-metric',[['total','总 Token'],['net','去缓存']],basis)}</div>
          <div class="report-choice"><span>图片配色</span>${tabs('report-theme',[['light','浅色'],['dark','深色']],this.theme)}</div>
          <div class="report-options">
            ${option('names','显示项目和模型名称',m.names,privateMode)}
            <small class="${m.names?'report-caution':''}">${foot}</small>
            ${option('cost','包含估算费用',available&&this.includeCost,privateMode||!available)}
            ${!available&&!privateMode?'<small>所有用量都已定价后可选。</small>':''}
          </div>
          ${m.warning?`<div class="notice">${html(m.warning)}</div>`:''}
          <div class="report-files">${action('report-png','保存 PNG','export','primary')}${action('report-md','导出 Markdown','export')}</div>
          <small>图片展示前三名，Markdown 包含完整排行和分时明细。</small>
        </section>
        <section class="panel report-insights">
          <h2>用量解读</h2>
          <div class="report-result"><small>${html(p.period)}</small><b>${html(metric)} · ${integer(total[basis])}</b></div>
          ${prev?`<div class="report-result"><small>${html(p.basePeriod)}</small><b>${html(p.compare)} · ${integer(prev[basis])}</b></div>`:''}
          <p>${html(m.change)}</p>
          ${peak?`<button data-action="report-peak" class="report-peak">
            <span>${icon('trend',18)} 峰值 ${html(peak.name)}</span>
            <span>查看会话 ${icon('right',14)}</span></button>`:''}
          <small>${p.open?'本期尚未结束，按相同本地时刻对比。':'按完整自然周期对比。'}${p.mode==='month'?'各月天数可能不同。':''}计数以本机保留的记录为准。</small>
        </section>
      </div>
    </div>`
  }
  peakScope(data,filters,prefs){
    if(!this.snapshot?.m.peak)return
    const {m,current}=this.snapshot
    const day=m.byHour?m.period.from:m.peak.name
    const hour=m.byHour?Number(m.peak.name.slice(0,2)):null
    const scope=analyze({...data,rows:current.rows},{...filters,range:'custom',from:day,to:day,hour},prefs)
    // Keep an open peak's detail and CSV on the same exclusive upper bound
    // as its preview, even if more events arrive while the drawer is open.
    const end=m.period.cut
    if(end&&day===m.period.today&&(hour===null||hour===new Date(end).getHours())){
      const start=date(day).setHours(hour??0,0,0,0)
      scope.bounds={start,end}
      scope.hour=null
    }
    return {scope,name:m.metric+'峰值 · '+integer(m.peak.amount)+' Token',side:m.period.title,type:'report',field:m.basis}
  }
  setDate(v){
    if(!v||!/^\d{4}-\d\d-\d\d$/.test(v)||iso(date(v))!==v||v<this.first||v>this.period.today)return
    this.anchor=v===this.period.today?'':v
  }
  async command(id,key){
    const p=this.period
    switch(id){
      case 'report-cycle':this.mode=key;break
      case 'report-prev':this.setDate(p.previousDay);break
      case 'report-next':this.setDate(p.next);break
      case 'report-current':this.anchor='';break
      case 'report-date':this.setDate(key);break
      case 'report-metric':this.basis=key;break
      case 'report-theme':this.theme=key;break
      case 'report-names':this.names=key;break
      case 'report-cost':this.includeCost=key;break
      case 'report-png':case 'report-md':return this.save(id.slice(7))
      default:return
    }
    this.ui.render(true)
  }
  async save(format){
    const snapshot=this.snapshot
    if(!snapshot)return
    const {canvas,m}=snapshot
    const name=`codex-${m.period.mode}-${m.period.from}_${m.period.to}-${m.basis}.${format}`
    const file=format==='png'?await new Promise(resolve=>canvas.toBlob(resolve,'image/png')):
      new Blob([markdown(m)],{type:'text/markdown;charset=utf-8'})
    if(!file)throw Error('生成文件失败，请重试')
    if(snapshot!==this.snapshot)throw Error('报告已更新，请按新预览重新导出')
    this.ui.saveBlob(file,name)
  }
}
