import assert from 'node:assert/strict'
import {decode,analyze,buckets,period,shift,csv,chartPeriod,summarize} from '../meter/web/stats.js'
import {traceReport,traceExport,spanLabel} from '../meter/web/trace.js'
import {decodeActivity,liveReport,sliceOf,duration,activeTimer} from '../meter/web/live.js'
import {comparison,comparisonCsv,difference,candidates} from '../meter/web/measure.js'
const d=decode({projects:['P','Q'],models:['A','B'],sessions:{1:['main','One',0,0,false],2:['child','Two',1,1,true]},
 rows:[[1,2024030111,0,100,60,30,10,130,0,1,130,1,1],
       [1,2024022910,0,200,40,10,4,210,0,2,120,2,2],
       [2,2024022911,1,500,400,10,3,510,10,1,510,3,3],
       [2,2024022012,1,100,0,20,0,120,0,1,120,4,4]]})
const f={range:'7',project:'',model:'',kind:'',archive:''}, p={rates:{A:[2,1,3]}}
const a=analyze(d,f,p,'2024-03-01')
assert.equal(a.from,'2024-02-24')
assert.equal(a.total.total,850)
assert.equal(a.total.net,350)
assert.equal(a.total.active,2)
assert.equal(a.total.hit,62.5)
assert.equal(a.total.reason,17)
assert.equal(a.total.count,4)
assert.equal(a.prev.total,120)
assert.equal(a.total.priced,340)
assert.equal(a.month.total,130)
assert.equal(a.total.cost,620/1e6)
for(const k of ['hour','day','week','month'])assert.equal(buckets(a,k).reduce((n,g)=>n+g.total,0),850)
assert.equal(buckets(a,'hour').length,7*24)
assert.equal(buckets(a,'day',true)[3].total,120)
assert.equal(shift('2024-03-01',-1),'2024-02-29')
assert.equal(period({range:'month'},d.first,'2024-03-03').length,3)
assert.equal(analyze(d,{...f,kind:'0'},p,'2024-03-01').total.total,340)
assert.equal(analyze(d,{...f,archive:'1',model:'B',project:'Q'},p,'2024-03-01').total.total,510)
assert.equal(csv([['="hello"',42,' @hidden']]),'\ufeff"\'=""hello""","42","\' @hidden"')
console.log('PASS · local dates, comparison, filters, cache, pricing, monthly scope, CSV')
{
  const start=new Date(2024,1,29,23,59,59,500).getTime()
  const record={start,end:start+2456,step:1000,rows:[
    [1,0,'A',100,60,30,10,130,0,1,130,start,start],
    [2,2,'B',500,400,10,3,510,10,1,510,start+2000,start+2000]]}
  const snapshot=decodeActivity(record,d)
  const live=liveReport(snapshot,d,{...f,hour:10},p)
  assert.equal(live.from,'2024-02-29')
  assert.equal(live.to,'2024-03-01')
  assert.equal(live.total.total,640)
  assert.equal(live.total.net,180)
  assert.equal(live.total.priced,130)
  assert.equal(live.total.cost,230/1e6)
  assert.deepEqual(live.series.map(g=>g.count),[1,0,1])
  const focus=liveReport(sliceOf(live,2),d,f,p)
  assert.equal(focus.series.length,1)
  assert.equal(focus.bounds.end,record.end)
  assert.equal(focus.total.net,110)
  assert.equal(liveReport(snapshot,d,{...f,kind:'1',archive:'1',project:'Q',model:'B'},p).total.total,510)
  assert.equal(liveReport({...snapshot,rows:[]},d,f,p).total.total,0)
  assert.equal(decodeActivity(record,{...d,models:['A']}),null)
  assert.equal(duration(90060000),'25:01:00')
  assert.equal(activeTimer([[start,0]]),start)
  assert.equal(activeTimer([[start,start+2]]),0)
  console.log('PASS · live timestamps, empty intervals, drilldowns, cross-midnight filters, cost and stale metadata')
}
const grouped=decode({projects:['a','b'],models:['One','Two'],chats:{1:['id','task',true,'root'],4:['orphan','task',false,'other']},
 sessions:{1:['main','task',0,0,false,1],2:['agent','',1,1,false,1],3:['review','',1,2,false,1],4:['solo','',0,2,true,4]},
 rows:[[1,2024022810,0,50,45,10,5,60,0,1,60,1,1],
       [1,2024022911,0,100,50,20,10,120,0,1,120,2,2],
       [2,2024022911,0,50,30,40,20,90,0,1,90,3,3],
       [3,2024022912,1,500,480,20,10,520,0,2,260,4,4],
       [4,2024022913,1,200,100,80,40,280,0,1,280,5,5]]})
const old=analyze(grouped,{...f,range:'yesterday'},p,'2024-03-01')
assert.equal(old.from,'2024-02-29')
assert.equal(old.to,old.from)
assert.equal(old.prev.total,60)
assert.equal(old.chats.length,2)
assert.deepEqual(old.byChat.get(1).parts,[120,90,520])
assert.deepEqual(old.byChat.get(1).partsNet,[70,60,40])
assert.equal(old.byChat.get(1).net,170)
assert.equal(old.roles[2].net,220)
assert.equal(old.byChat.get(1).projects.size,2)
assert.equal(analyze(grouped,{...f,project:'b'},p,'2024-03-01').byChat.get(1).total,610)
assert.equal(analyze(grouped,{...f,model:'Two'},p,'2024-03-01').byChat.get(1).total,520)
assert.equal(analyze(grouped,{...f,kind:'2',archive:'0'},p,'2024-03-01').total.total,520)
assert.equal(buckets(old,'day'),buckets(old,'day'))
assert.equal(buckets(old,'week',true)[0].total,60)
console.log('PASS · role amounts, conversation aggregation, yesterday, cache reuse, filters')
{
  const start=new Date(2024,1,29,10).getTime()
  const snap={start,end:start+120000,step:60000,rows:old.rows.map((r,i)=>({...r,bucket:i%2}))}
  const run=(chatRef,filters={},win=snap)=>liveReport(win,grouped,{...f,chatRef,...filters},{rates:{One:[1,0,2]}})
  const task=run('root'),other=run('other'),all=run('')
  assert.equal(task.total.total,730)
  assert.equal(task.excluded,280)
  assert.equal(task.total.total+other.total.total,all.total.total)
  assert.equal(run('root',{project:'b'}).total.total,610)
  assert.equal(run('root',{model:'One'}).total.total,210)
  assert.equal(run('root',{kind:'2'}).total.total,520)
  assert.equal(run('root',{archive:'1'}).total.total,0)
  assert.equal(run('missing').total.total,0)
  assert(run('missing').missing)
  assert.equal(liveReport(sliceOf(task,0),grouped,{...f,chatRef:'root'},p).total.total,task.series[0].total)
  assert.deepEqual(task.byChat.get(1).parts,[120,90,520])
  const list=candidates(grouped,snap,ref=>grouped.byRef.get(ref).title)
  assert.equal(list.length,2)
  assert.equal(list.find(v=>v.chat.ref==='root').total,730)
  const model=comparison(task,other,'net')
  assert.equal(model.main.delta,task.total.net-other.total.net)
  assert.equal(model.roles.reduce((s,r)=>s+r.delta,0),model.main.delta)
  assert.equal(model.rows.find(v=>v.key==='pace').x,task.total.net/2)
  assert.equal(model.rows.find(v=>v.key==='cost').delta,null)
  assert.equal(model.rows.find(v=>v.key==='hit').relative,null)
  assert.equal(comparison(task,run('missing'),'net').main.delta,null)
  assert.equal(difference('net',100,0).relative,null)
  assert.equal(difference('hit',90,70).delta,20)
  assert.equal(comparison(run('root',{}, {...snap,end:start+50000,step:25000}),other,'net').rows.find(v=>v.key==='pace').x,null)
  assert.equal(comparisonCsv(model,'').find(r=>r[0]==='总 Token')[4],450)
  console.log('PASS · simultaneous chats, same titles, locked roles, missing groups, comparison rates and coverage')
}

const span={from:'2024-02-20',to:'2024-03-03'}
assert.deepEqual(chartPeriod('2024-02','month',span),{range:'custom',from:span.from,to:'2024-02-29',hour:null})
assert.equal(chartPeriod('2024-03','month',span).to,span.to)
assert.equal(chartPeriod('2024-02-27','week',span).to,span.to)
assert.equal(chartPeriod('2024-02-29 00:00','hour',span).hour,0)
assert.equal(spanLabel('2024-02-29','2024-02-29',0),'2024-02-29 00:00 – 00:59')
const stamp={...f,range:'custom',from:'2024-03-01',to:'2024-03-01',hour:11}
const point=analyze(d,stamp,p,'2024-03-01')
assert.equal(point.total.total,130)
assert.equal(point.prev.total,510)
assert.equal(point.prior,'2024-02-29')
assert.equal(point.priorEnd,point.prior)
const report=(type,field='total',query='',view=point)=>traceReport(view,d,{type,field,query,sort:'impact',kinds:['main','agent','review']})
for(const type of ['chats','roles','models','projects']){
  for(const field of ['net','total','fresh','cache','output','input','reason','count']){
    const {rows}=report(type,field)
    assert.equal(rows.reduce((n,g)=>n+g.current,0),point.total[field])
    assert.equal(rows.reduce((n,g)=>n+g.previous,0),point.prev[field])
    assert.equal(rows.reduce((n,g)=>n+g.delta,0),point.total[field]-point.prev[field])
  }
}
assert.deepEqual(report('projects').rows.map(r=>r.delta),[-510,130])
assert.equal(report('chats','total','MAIN').rows.length,1)
assert.equal(report('models','hit').rows[0].delta,null)
assert.deepEqual(report('projects','active').rows.map(g=>[g.key,g.current,g.previous,g.delta]),
  [[0,1,0,1],[1,0,1,-1]])
const custom=analyze(d,{...stamp,hour:null,compareFrom:'2024-02-20'},p,'2024-03-01')
assert.equal(custom.prev.total,120)
const noHistory=analyze(d,{...stamp,compareFrom:'2024-01-20'},p,'2024-03-01')
assert.equal(report('projects','total','',noHistory).comparable,false)
assert.equal(report('projects','total','',noHistory).rows[0].delta,null)
const onlyOld=analyze(d,{...stamp,hour:10},p,'2024-03-01')
assert.equal(report('projects','total','',onlyOld).rows[0].delta,-210)
const exported=traceExport(report('projects'),{total:'总 Token'})
assert.equal(exported.length,3)
assert.equal(exported[1][exported[0].indexOf('增减')],-510)
const subset=summarize(old.rows,'chats',[old.chats[0]],grouped.models,p.rates)
assert.equal(subset.total.total,730)
assert.deepEqual(subset.roles.map(r=>r.total),[120,90,520])
assert.equal(subset.total.hit,100*(50+30+480)/650)
const hits=traceReport(old,grouped,{type:'chats',field:'hit',sort:'volume',query:'',kinds:[]})
const main=hits.rows.find(r=>r.id==='id')
assert.equal(main.current,subset.total.hit)
assert.equal(main.previous,90)
console.log('PASS · clipped periods, zero baseline, missing history, union, totals, weighted rates and search')
