import assert from 'node:assert/strict'
import {decode,analyze,buckets,period,shift,csv} from '../meter/web/stats.js'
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
const grouped=decode({projects:['a','b'],models:['One','Two'],chats:{1:['id','task',true],4:['orphan','',false]},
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
