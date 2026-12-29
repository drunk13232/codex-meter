import {integer,hitText,costText,share} from './digest.js'

const light={paper:'#ffffff',ink:'#161e38',muted:'#63708a',rule:'#e4e9f3',wash:'#f1f4fc',
  primary:'#5057e7',bar:'#acaffb',green:'#13ac8c',gold:'#ec9840',start:'#484edd',end:'#6351dc'}
const dark={paper:'#111727',ink:'#f1f5ff',muted:'#a9b6d0',rule:'#2e3852',wash:'#202a43',
  primary:'#9ca7ff',bar:'#505b9c',green:'#43ccaa',gold:'#ffb15b',start:'#313c99',end:'#473789'}
export const posterSize=[1520,1720]

// Draw the final file once at 2x. The dashboard preview scales this same
// canvas, so export never needs a screenshot or an external rendering service.
export function drawPoster(canvas,m,theme){
  const [width,height]=posterSize
  canvas.width=width;canvas.height=height
  const c=canvas.getContext('2d',{alpha:false})
  if(!c)throw Error('浏览器未启用画布，可下载 Markdown 报告')
  c.scale(2,2)
  const t=theme==='dark'?dark:light
  const rect=(x,y,w,h,r,fill)=>{
    if(w<=0||h<=0)return
    c.fillStyle=fill;c.beginPath();c.roundRect(x,y,w,h,Math.min(r,w/2,h/2));c.fill()
  }
  const text=(s,x,y,size=15,weight=400,color=t.ink,max=680,align='left',fit=false)=>{
    let v=String(s)
    const font=()=>{c.font=weight+' '+size+'px "Segoe UI","Microsoft YaHei UI","Microsoft YaHei",sans-serif'}
    font()
    if(fit)while(size>11&&c.measureText(v).width>max){size--;font()}
    if(c.measureText(v).width>max){
      const chars=Array.from(v)
      while(chars.length&&c.measureText(chars.join('')+'…').width>max)chars.pop()
      v=chars.join('')+'…'
    }
    c.fillStyle=color;c.textAlign=align;c.textBaseline='middle';c.fillText(v,x,y)
  }
  const right=(v,x,y,size,weight,color,w)=>text(v,x,y,size,weight,color,w,'right',true)
  const rule=y=>rect(34,y,692,1,0,t.rule)
  const {period:p,basis,total,points,peak,metric}=m
  const amount=total[basis],roles=[t.primary,t.green,t.gold]
  const heading=(v,y)=>text(v,34,y,19,650)
  rect(0,0,760,860,0,t.paper)
  rect(34,29,39,39,12,'#5157ec')
  c.save();c.translate(34,29)
  for(const [x,y,h,color] of [[8.5,25,12.5,'#a5e9ea'],[15,29,20,'#ffffff'],[23.5,26,11.5,'#b8bfff']]){
    c.fillStyle=color;c.beginPath();c.moveTo(x,y);c.lineTo(x+h*.4,y-h)
    c.lineTo(x+h*.4+5,y-h);c.lineTo(x+5,y);c.fill()
  }
  c.restore()
  text('Codex Meter',84,47,23,700)
  rect(238,37,1,23,0,t.rule)
  text(p.title,254,48,17,600,t.muted)
  right((p.from===p.to?p.from:p.from+'  —  '+p.to).replaceAll('-','.'),726,39,17,600,t.ink,338)
  right(p.open?'截至 '+p.period.slice(-8)+' · 本地时间':'完整自然'+({day:'日',week:'周',month:'月'}[p.mode]),726,62,14,400,t.muted,338)

  const g=c.createLinearGradient(32,80,722,267)
  g.addColorStop(0,t.start);g.addColorStop(1,t.end)
  rect(34,90,692,174,21,g)
  c.save();c.clip()
  for(let i=0;i<17;i++){
    c.strokeStyle='rgba(222,236,255,'+(.085-i*.0025)+')'
    c.lineWidth=1.2;c.beginPath();c.moveTo(105+i*9,285)
    c.bezierCurveTo(469+i*8,217-i*5,258+i*17,121-i*4,592+i*8,59)
    c.stroke()
  }
  c.restore()
  const pale='#e0e6ff',white='#ffffff'
  text(metric,61,124,17,500,pale)
  text(integer(amount),59,173,48,700,white,372,'left',true)
  text(m.change,61,230,16,500,white,378,'left',true)
  rect(458,118,1,116,0,'rgba(255,255,255,.23)')
  const side=basis==='net'?['总 Token',total.total]:['去缓存用量',total.net]
  for(const [i,[name,val]] of [side,['输出',total.output],['缓存命中率',hitText(total)]].entries()){
    const y=137+i*41
    text(name,482,y,14,500,pale)
    right(typeof val==='string'?val:integer(val),702,y,18,600,white,134)
  }
  const counts=[[m.chats,'组对话'],[m.projects.length,'个项目'],[m.models.length,'个模型'],[total.count,'条记录']]
  counts.forEach(([v,name],i)=>{
    if(i)rect(34+173*i,285,1,19,0,t.rule)
    text(integer(v)+' '+name,120+173*i,295,16,600,t.ink,163,'center',true)
  })
  rule(326)
  heading(m.byHour?'分时用量':'每日用量',357)
  const tickName=v=>m.byHour?v:v.slice(5).replace('-','/')
  right(peak?'峰值  '+tickName(peak.name)+'  ·  '+integer(peak.amount)+' Token':'当前口径没有用量',726,357,15,500,t.muted,510)
  const chartTop=389,chartHeight=94,barWidth=692/points.length
  for(const y of [chartTop,chartTop+chartHeight/2,chartTop+chartHeight])rect(34,y,692,1,0,t.rule)
  const labelStep=Math.max(1,Math.ceil(points.length/8))
  points.forEach((v,i)=>{
    const h=peak&&v.amount?Math.max(2,chartHeight*v.amount/peak.amount):0
    const x=34+(i+.5)*barWidth,w=Math.min(64,barWidth*.68)
    rect(x-w/2,chartTop+chartHeight-h,w,h,4,v===peak?t.primary:t.bar)
    const last=points.length-1
    if(i===last||i%labelStep===0&&last-i>=Math.ceil(54/barWidth)){
      text(tickName(v.name),Math.max(57,Math.min(703,x)),505,13,500,t.muted,60,'center')
    }
  })
  heading('用量来源',550)
  right(metric,726,550,14,500,t.muted,200)
  rect(34,572,692,12,6,t.wash)
  c.save();c.clip()
  let left=34
  m.roles.forEach((r,i)=>{
    const w=amount?692*r.amount/amount:0
    rect(left,572,w,12,0,roles[i]);left+=w
  })
  c.restore()
  m.roles.forEach((r,i)=>{
    const x=34+i*236
    rect(x,604,10,10,3,roles[i])
    text(r.name,x+17,609,14,500,t.muted)
    text(share(r.amount,amount),x+82,609,15,650,t.ink)
    right(integer(r.amount),x+213,609,14,500,t.muted,78)
  })
  rule(639)
  rect(380,663,1,124,0,t.rule)
  for(const [i,[name,list]] of [['项目',m.projects],['模型',m.models]].entries()){
    const x=34+i*369
    text(name+'用量',x,668,18,650)
    right('TOP 3',x+323,669,13,600,t.muted,86)
    list.slice(0,3).forEach((v,j)=>{
      const y=702+j*36
      rect(x,y-11,24,22,6,t.wash)
      text(j+1,x+12,y,13,700,t.primary,20,'center')
      text(v.name,x+34,y,15,500,t.ink,154)
      right(integer(v.amount),x+322,y,16,600,t.ink,127)
    })
  }
  rule(803)
  const foot=[m.names?'显示名称':'名称已隐藏',costText(total)?'估算费用 '+costText(total):'本机日志'].join(' · ')
  text(m.scope,34,m.warning?820:831,14,500,t.muted,416)
  if(m.warning)text(m.warning,34,841,13,500,t.gold,416)
  right(foot,726,831,14,500,t.muted,264)
}
