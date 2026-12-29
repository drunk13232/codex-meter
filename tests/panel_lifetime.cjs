/* Suspend the isolated dashboard's timer callbacks while real service time advances. */
const fs=require('node:fs'), path=require('node:path'), assert=require('node:assert/strict')
const {spawn}=require('node:child_process')
const {chromium}=require(process.env.PLAYWRIGHT_DIR||'playwright')
const wait=ms=>new Promise(resolve=>setTimeout(resolve,ms))

async function run(){
  const dir=fs.mkdtempSync(path.resolve('build/panel-'))
  const home=path.join(dir,'demo'), logs=path.join(home,'sessions')
  fs.mkdirSync(logs,{recursive:true})
  fs.writeFileSync(path.join(dir,'settings.json'),'{"refresh":5}')
  const log=path.join(logs,'live.jsonl')
  const add=(id,n)=>fs.appendFileSync(log,JSON.stringify({type:'token_usage_record',timestamp:new Date().toISOString(),
    payload:{response_id:id,thread_id:'live',model:'example',usage:{input_tokens:n,total_tokens:n}}})+'\n')
  add('first',120)
  const proc=spawn(path.resolve(process.env.METER_TEST_EXE||'Codex Meter.exe'),['--headless'],{
    windowsHide:true,stdio:'ignore',env:{...process.env,METER_DATA:dir,CODEX_HOME:home}})
  proc.unref()
  let marker,url
  for(let i=0;i<150&&!url;i++){
    await wait(100)
    marker=fs.readdirSync(dir).find(n=>n.endsWith('.url'))
    if(marker)url=fs.readFileSync(path.join(dir,marker),'ascii')
  }
  assert(url,'startup')
  const [base,key]=url.split('#')
  const status=async()=>await (await fetch(base+'api/status',{headers:{'X-Meter':key}})).json()
  const edge=await chromium.launch({headless:true,executablePath:process.env.EDGE_PATH||'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'})
  try{
    const page=await edge.newPage()
    const errors=[]
    let polls=0
    page.on('request',r=>{if(r.url()===base+'api/status')polls++})
    page.on('pageerror',e=>errors.push(e.message))
    const clock=new Date()
    await page.clock.install({time:clock})
    await page.clock.pauseAt(new Date(+clock+1000))
    assert.equal((await fetch(base+'api/panel')).status,403)
    const connected=page.waitForResponse(r=>r.url()===base+'api/panel',{timeout:8000})
    await page.goto(url)
    assert.equal((await connected).status(),200)
    const expectTotal=n=>page.waitForFunction(n=>document.querySelector('.kpi strong')?.textContent===String(n),n,{timeout:12000})
    await expectTotal(120)
    const initial=await status()
    assert(!initial.orb.active)
    const before=polls
    console.log('Page timers paused with no orb, waiting beyond the 30 second headless idle timeout')
    await wait(34000)
    add('second',240)
    await wait(5000)
    assert.equal(polls,before,'there must be no periodic status calls')
    console.log('No panel polling for 39 seconds, launcher exit code',proc.exitCode)
    await page.clock.resume()
    assert.equal(proc.exitCode,null,'service exited while panel was frozen')
    assert.equal((await status()).instance,initial.instance)
    await expectTotal(360)
    assert.deepEqual(errors,[])
    console.log('PASS - original dashboard resumed with 360, no service restart')
  }finally{await edge.close()}
  for(let i=0;i<95&&proc.exitCode===null;i++)await wait(500)
  assert.equal(proc.exitCode,0,'service did not exit after panel closed')
  assert(!fs.existsSync(path.join(dir,marker)))
  console.log('PASS - service exits once the panel actually closes')
}
run().catch(err=>{console.error(err);process.exitCode=1})
