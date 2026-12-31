/* Exercise the actual UI with a deliberately paused link migration. */
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict')
const {chromium}=require(process.env.PLAYWRIGHT_DIR||'playwright')
async function run(){
  const browser=await chromium.launch({headless:true,executablePath:process.env.EDGE_PATH||'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'})
  try{
    const page=await browser.newPage({viewport:{width:1050,height:780}})
    page.setDefaultTimeout(8500)
    const errors=[]
    page.on('pageerror',e=>errors.push(e.message))
    const base='http://127.0.0.1:43999/'
    let pending=1,version=1,queued=false,requests=0,total=103
    const date=new Date(),h=date.getFullYear()*1e6+(date.getMonth()+1)*1e4+date.getDate()*100
    const prefs={theme:'light',private:true,refresh:0,budget:0,rates:{},unit:'compact'}
    const status=()=>({busy:!!pending,total:2,done:2,failed:0,updated:Date.now(),version,linking:pending,
      prefs,queued,orb:{available:true,active:false},instance:'fixture'})
    const payload=()=>({version,private:true,metrics:{pending},errors:[],limits:[],projects:['项目 001'],models:['example-model'],
      chats:pending?{1:['1','',true],2:['2','',false]}:{1:['1','',true]},
      sessions:{1:['1','',0,0,false,1],2:['2','',0,2,false,pending?2:1]},
      rows:[[1,h,0,total-3,40,3,1,total,0,1,total,Date.now(),Date.now()],[2,h,0,70,40,5,2,75,0,1,75,Date.now(),Date.now()]]})
    await page.route('**/*',r=>{
      const url=r.request().url()
      assert(url.startsWith(base))
      const part=url.slice(base.length)
      if(part==='api/status')return r.fulfill({json:status()})
      if(part==='api/sync'){
        assert.equal(r.request().method(),'POST')
        assert.deepEqual(r.request().postDataJSON(),{full:false})
        queued=true
        requests++
        return r.fulfill({json:{busy:true,queued:true,total:2,done:2}})
      }
      if(part==='api/data')return r.fulfill({json:payload()})
      const file=part||'index.html'
      if(!['index.html','style.css','mark.svg','stats.js','trace.js','live.js','measure.js','digest.js','poster.js','reports.js','ranking.js','app.js'].includes(file))return r.abort()
      return r.fulfill({path:path.resolve('meter/web',file)})
    })
    await page.goto(base+'#chats')
    const click=s=>page.locator(s).first().evaluate(el=>el.click())
    await page.locator('.empty').filter({hasText:'正在关联主对话'}).waitFor()
    assert(await page.locator('[data-action=export]').isDisabled())
    await click('[data-action=sync]')
    await page.getByText(/刷新已排队，本轮结束后再检查一次/).waitFor()
    assert.equal(requests,1)
    assert(await page.locator('.actions .orb').isVisible())
    await click('nav a[href="#overview"]')
    await page.waitForSelector('.kpi')
    assert.equal(await page.locator('.kpi strong').first().textContent(),'178')
    await click('[data-action=export]')
    assert.equal(await page.locator('option[value=chats]').count(),0)
    await click('dialog [data-action=close]')
    await click('nav a[href="#chats"]')
    await page.waitForSelector('.empty')
    pending=0;queued=false;version++
    await page.waitForSelector('tr[data-action=chat]')
    assert.equal(await page.locator('tr[data-action=chat]').count(),1)
    assert(await page.locator('[data-action=export]').isEnabled())
    await click('nav a[href="#sessions"]')
    await page.waitForSelector('.sessions-table')
    const initial=await page.locator('#view .scroll').evaluate(el=>{el.scrollLeft=150;return el.scrollLeft})
    assert(initial>0)
    await page.locator('#search').evaluate(el=>{el.focus();el.value='项目';el.dispatchEvent(new CompositionEvent('compositionstart',{bubbles:true}))})
    version++
    await page.waitForTimeout(2800)
    assert.equal(await page.locator('#search').inputValue(),'项目')
    await page.locator('#search').evaluate(el=>el.dispatchEvent(new CompositionEvent('compositionend',{bubbles:true})))
    await page.locator('#view .scroll').evaluate((el,x)=>el.scrollLeft=x,initial)
    await page.waitForTimeout(3000)
    assert.equal(await page.locator('#search').inputValue(),'项目')
    assert.equal(await page.locator('#view .scroll').evaluate(el=>el.scrollLeft),initial)
    // A route change can detach the editor before it gets compositionend.
    // A lost event must never block either kind of refresh on another page.
    await page.locator('#search').evaluate(el=>{
      el.focus()
      el.dispatchEvent(new CompositionEvent('compositionstart',{bubbles:true}))
    })
    await click('nav a[href="#overview"]')
    await page.waitForSelector('.kpi')
    total=200;version++
    await page.waitForFunction(()=>document.querySelector('.kpi strong')?.textContent==='275')
    total=240;version++
    await click('[data-action=sync]')
    await page.waitForFunction(()=>document.querySelector('.kpi strong')?.textContent==='315')
    assert.equal(requests,2)
    console.log('PASS · interrupted IME on navigation, original panel updated to 275 automatically and 315 after manual refresh')
    // The orb can change the refresh interval and ask for a scan while
    // settings is open. Only the diagnostics section normally gets replaced.
    await click('aside [data-action=settings]')
    await page.waitForSelector('#refresh')
    assert.equal(await page.locator('#refresh').inputValue(),'0')
    const updated=page.waitForResponse(r=>r.url()===base+'api/data')
    prefs.refresh=15
    total=310;version++
    await updated
    await page.waitForTimeout(300)
    assert.equal(await page.locator('#refresh').inputValue(),'15')
    console.log('PASS · settings follows a simultaneous interval and index change from the orb')
    assert.deepEqual(errors,[])
    console.log('PASS · queued manual refresh keeps orb controls, migration export guard, live transition, IME composition events and horizontal scroll on refresh')
  }finally{await browser.close()}
}
run().catch(e=>{console.error(e);process.exitCode=1})
