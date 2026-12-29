import assert from 'node:assert/strict'
import {csv} from '../meter/web/stats.js'
import {record,requestFor,exportRanking,RankingPage} from '../meter/web/ranking.js'

const stamp=+new Date(2024,1,29,12,34,56,789)
const items=[[7,5,stamp,'private-model',80,60,30,20,110,4,12000],
  [7,6,stamp,'other-model',0,0,10,0,10,0,0]]
const data={version:8,projects:[{name:'X:/private/project',label:'project'}],
  sessions:{7:{id:7,key:'private-identifier',title:'=private-title',kind:0,project:0}}}
const a={from:'2024-02-01',to:'2024-02-29',bySession:new Map([[7,{}]])}
const page=new RankingPage({})
const filters={project:'',model:'',kind:'',archive:''}
assert.deepEqual(requestFor(data,a,filters,page),{version:8,from:'2024-02-01',until:'2024-03-01',
  model:'',metric:'total',minimum:0,hit:null,top:100,page:0})
for(const f of [{project:'X:/private/project'},{kind:'0'},{archive:'0'}]){
  const body=requestFor(data,a,{...filters,...f},page)
  assert.deepEqual(body.ids,[7])
  assert(!JSON.stringify(body).includes('private'))
}
assert.equal(record(items[0]).net,50)
assert.equal(record(items[0]).hit,75)
assert.equal(record(items[1]).hit,null)
const output=exportRanking(items,25,data,['主会话'],'net')
const column=(row,k)=>row[output[0].indexOf(k)]
assert.equal(column(output[1],'时间'),'2024-02-29 12:34:56.789')
assert.equal(column(output[1],'去缓存用量'),50)
assert.equal(column(output[1],'排名'),26)
assert.equal(column(output[2],'缓存命中率 (%)'),'')
assert(csv(output).includes("'=private-title"))
const masked=exportRanking([...items,items[0]],0,{...data,private:true},['主会话'],'total')
assert(!/private|other-model|X:/.test(JSON.stringify(masked)+csv(masked)))
assert.equal(column(masked[1],'会话 ID'),'')
assert.equal(column(masked[1],'模型'),column(masked[3],'模型'))
assert.notEqual(column(masked[1],'模型'),column(masked[2],'模型'))
// Late replies must not restore old data after navigation or a privacy change.
let finish
const ui={api:()=>new Promise(resolve=>{finish=resolve}),html:s=>s,action:()=>'',tabs:()=>''}
const pending=new RankingPage(ui)
const view={innerHTML:'',querySelector:()=>null}
const draw=pending.mount(view,data,{...a,total:{count:2}},filters)
pending.reset()
view.innerHTML='private'
finish({changed:true})
await draw
assert.equal(view.innerHTML,'private')
assert.equal(pending.snapshot,null)
console.log('PASS · ranking scope, time, cache, anonymous exports, CSV and late response guard')
