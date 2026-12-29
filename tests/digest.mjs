import assert from 'node:assert/strict'
import {decode,analyze,iso} from '../meter/web/stats.js'
import {reportPeriod,reportCuts,clippedReport,digest,markdown,comparisonText} from '../meter/web/digest.js'
import {Reports} from '../meter/web/reports.js'

const now=new Date(2024,2,12,10,35,12,200)
const plan=(mode,anchor='',at=now,first='2022-01-01')=>reportPeriod(mode,anchor,at,first)
const day=plan('day'),week=plan('week'),month=plan('month')
assert.equal(day.prior,'2024-03-11')
assert.equal(day.priorEnd,day.prior)
assert.equal(new Date(day.baseCut).getMinutes(),35)
assert.equal(new Date(day.baseCut).getMilliseconds(),200)
assert.deepEqual([week.from,week.to,week.prior,week.priorEnd],['2024-03-11','2024-03-12','2024-03-04','2024-03-05'])
assert.deepEqual([month.from,month.prior,month.priorEnd],['2024-03-01','2024-02-01','2024-02-12'])
const leap=plan('month','2024-02-16')
assert.deepEqual([leap.from,leap.to,leap.prior,leap.priorEnd],['2024-02-01','2024-02-29','2024-01-01','2024-01-31'])
assert.equal(leap.cut,0)
assert.equal(leap.compare,'前一个月')
assert.match(comparisonText(10001,10000,day),/增加不足 0.1%/)
assert.equal(plan('week','2024-01-01').prior,'2023-12-25')
assert(plan('month','',new Date(2024,2,31,11)).reason)
assert(plan('day','',now,'2024-03-12').reason)
assert.equal(plan('day','2099-01-01').from,iso(now))
assert.match(comparisonText(15,0,day),/未计算变化率/)

const ms=(day,minute,month=2)=>+new Date(2024,month,day,10,minute)
const row=(day,first,last,amount,model=0,id=1,month=2)=>[id,2024000010+(month+1)*10000+day*100,model,
  amount,amount/2,10,2,amount+10,0,first===last?1:2,amount,ms(day,first,month),ms(day,last,month)]
const data=decode({
  projects:['D:/hidden/Alpha','D:/hidden/Beta|*<[arg]>'],models:['private-model','other-model'],
  chats:{1:['hidden-chat','Title',true,'private-ref']},
  sessions:{1:['hidden-id','Title',0,0,false,1],2:['id-2','Secret',1,1,true,1]},
  rows:[row(11,25,50,600),row(11,45,45,300,1,2),row(12,20,20,160),row(12,31,42,240,1,2),
    row(29,4,5,300,0,1,1),row(31,2,3,900,0,1,0),row(1,13,14,90,0,1,0)]})
const f={kind:'',archive:'',project:'',model:''},prefs={rates:{'private-model':[5,1,8]}}
function compute(p,filters=f){
  return analyze(data,{...filters,range:'custom',from:p.from,to:p.to,compareFrom:p.prior,compareUntil:p.priorEnd},prefs,p.today)
}
const edges={[day.cut]:[[2,2024031210,'other-model',100,80,5,2,105,0,1,105,ms(12,31),ms(12,31)]],
  [day.baseCut]:[[1,2024031110,'private-model',200,180,10,2,210,0,1,210,ms(11,25),ms(11,25)]]}
const raw=compute(day)
assert.deepEqual(reportCuts(raw,day),[day.cut,day.baseCut])
assert.throws(()=>clippedReport(data,raw,day,prefs,{}))
const a=clippedReport(data,raw,day,prefs,edges)
assert.equal(a.total.total,275)
assert.equal(a.prev.total,210)
assert.equal(a.total.net,115)
assert.equal(a.prev.net,30)
assert.equal(a.byChat.size,1)
assert.equal(a.total.count,2)
assert.deepEqual(a.roles.map(g=>g.total),[170,105,0])
const filtered={...f,project:data.projects[0].name,model:data.models[0]}
const one=clippedReport(data,compute(day,filtered),day,prefs,edges)
assert.equal(one.total.total,170)
assert.equal(one.prev.total,210)
const full=clippedReport(data,compute(leap),leap,prefs,{})
assert.equal(full.total.total,310)
assert.equal(full.prev.total,1010)
const m=digest(a,data,day,f,{basis:'net',includeCost:true})
assert.equal(m.total.cost,null)
assert.equal(m.points.length,11)
assert.equal(m.peak.name,'10:00')
const reports=new Reports({})
reports.snapshot={m,current:a}
const peak=reports.peakScope(data,f,prefs).scope
assert.equal(peak.total.total,275)
assert.deepEqual(peak.bounds,{start:ms(12,0),end:+now})
assert.equal(peak.hour,null)
const monthRows=clippedReport(data,compute(month),month,prefs,edges)
const monthly=digest(monthRows,data,month,f,{basis:'total'})
reports.snapshot={m:monthly,current:monthRows}
assert.equal(reports.peakScope(data,f,prefs).scope.bounds,undefined) // A completed day
assert.equal(monthly.peak.name,'2024-03-11')
const weekDay=plan('week','',new Date(2024,2,11,10,55))
const monday=clippedReport(data,compute(weekDay),weekDay,prefs,{})
reports.snapshot={m:digest(monday,data,weekDay,f,{basis:'total'}),current:monday}
assert.deepEqual(reports.peakScope(data,f,prefs).scope.bounds,{start:+new Date(2024,2,11),end:weekDay.cut})
let finishDownload
reports.snapshot={m,current:a,canvas:{toBlob:resolve=>{finishDownload=resolve}}}
const download=reports.save('png')
reports.reset()
finishDownload(new Blob())
await assert.rejects(download,/报告已更新/)
assert.equal(m.projects.reduce((v,r)=>v+r.amount,0),m.total.net)
assert.equal(m.roles.reduce((v,r)=>v+r.amount,0),m.total.net)
assert(!/hidden|Alpha|Beta|private-|other-model|Title|Secret/.test(JSON.stringify(m)+markdown(m)))
const secret=digest(one,{...data,private:true},day,filtered,{basis:'total',names:true,includeCost:true})
assert.equal(secret.total.cost,null)
assert.equal(secret.prev.cost,null)
assert(!/hidden|Alpha|private-model/.test(markdown(secret)))
const named=digest(a,data,day,f,{basis:'net',names:true})
const md=markdown(named)
assert(md.includes('Alpha')&&md.includes('Beta&#124;')&&md.includes('private-model'))
assert(!/hidden|Title|Secret|<\[arg\]>/.test(md))
assert.equal(digest(one,data,day,filtered,{basis:'total',includeCost:true}).total.cost,560/1e6)
console.log('PASS · calendar reports, same-time comparison, clipped hours, metadata privacy, filters, Markdown and coverage')
