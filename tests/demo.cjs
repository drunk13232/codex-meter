// Generate all inputs in the test's isolated CODEX_HOME. No user logs required.
const fs=require('node:fs')
const path=require('node:path')
const projects=['Aurora Studio','Orbit API','Atlas Docs','Pixel Garden','Luna CLI','Notebook']
const titles=['整理组件库和主题色','优化检索与分页','补全接口示例','调整地图光照','新增批量导出','修复离线同步']
const models=['gpt-5.4','gpt-5.3-codex','gpt-5.4-mini']

function makeDemo(home){
  const now=new Date()
  const names=[]
  let seed=2026,total=0,groups=0
  const random=n=>{
    seed=(Math.imul(seed,1664525)+1013904223)>>>0
    return Math.floor(seed/2**32*n)
  }
  for(const folder of ['sessions','archived_sessions']){
    fs.mkdirSync(path.join(home,folder),{recursive:true})
  }
  for(let day=59;day>=0;day--){
    const start=new Date(now.getFullYear(),now.getMonth(),now.getDate()-day)
    const volume=1+random(5)
    for(let task=0;task<volume;task++){
      const project=[0,0,0,0,1,1,1,2,2,3,4,5][random(12)]
      const root=`demo-${day}-task-${task}`
      const count=14+random(66)
      groups++
      names.push(JSON.stringify({id:root,thread_name:titles[project]}))
      for(let role=0;role<3;role++){
        const id=role===0?root:root+'-child-'+role
        const model=role===2?'codex-auto-review':models[random(models.length)]
        const events=[]
        const entries=[count,Math.ceil(count*.26),2+random(4)][role]
        const stamp=i=>new Date(day?start.getTime()+((8+task*2)*60+i)*60000:
          now.getTime()-((entries-i)*(3400-task*385-role*173)/entries+task*38+6)*1000).toISOString()
        const append=(type,payload,i=0)=>events.push(JSON.stringify({timestamp:stamp(i),type,payload}))
        append('session_meta',{id,session_id:root,parent_thread_id:role?root:undefined,
          source:role?'subagent':'cli',cwd:'C:/demo/'+projects[project]})
        append('turn_context',{model})
        for(let i=0;i<entries;i++){
          const input=role===2?3000+random(8000):10000+random(68000)
          const output=250+random(2100)
          const cache=Math.floor(input*(.64+random(34)/100))
          const usage={input_tokens:input,cached_input_tokens:cache,output_tokens:output,
            reasoning_output_tokens:Math.floor(output*.48),total_tokens:input+output}
          total+=usage.total_tokens
          append('token_usage_record',{thread_id:id,response_id:id+'-'+i,model,usage},i)
        }
        if(!day&&!role){
          const t=Math.floor(now.getTime()/1000)
          append('event_msg',{type:'token_count',rate_limits:{limit_id:'codex',
            primary:{window_minutes:300,used_percent:36,resets_at:t+7800},
            secondary:{window_minutes:10080,used_percent:58,resets_at:t+273600}}},entries)
        }
        const folder=day>35?'archived_sessions':'sessions'
        fs.writeFileSync(path.join(home,folder,id+'.jsonl'),events.join('\n')+'\n')
      }
    }
  }
  fs.writeFileSync(path.join(home,'session_index.jsonl'),names.join('\n')+'\n')
  return {total,groups}
}
module.exports={makeDemo,projects}
