'use strict'
const assert=require('node:assert/strict')
const fs=require('node:fs'),path=require('node:path')
const {spawnSync,spawn}=require('node:child_process')
const binary=path.resolve(process.argv[2]||'bin/engine/OfficeFlow.Engine.exe')
const base=path.resolve('artifacts')
fs.mkdirSync(base,{recursive:true})
const root=fs.mkdtempSync(path.join(base,'批次 恢复-'))
const cli=(task,crash='')=>{
 const out=spawnSync(binary,[root],{input:JSON.stringify(task)+'\n',encoding:'utf8',windowsHide:true,
    env:{...process.env,OFFICEFLOW_TEST_CRASH:crash,OFFICEFLOW_TEST_MODE:'1',OFFICEFLOW_CONTROL:''},timeout:360000,maxBuffer:64000000})
 if(crash){assert.equal(out.status,77,out.stderr);return}
 assert.equal(out.status,0,out.stderr||out.error?.message)
 const r=JSON.parse(out.stdout)
 assert(r.ok,r.error)
 return r.result
}
function files(dir){return fs.readdirSync(dir).filter(f=>f.endsWith('.pdf'))}
const example=cli({op:'example',action:'notice'})
const task={...example,op:'run',action:'notice',options:{engine:'builtin'}}
for(const mark of ['after-plan','after-stage','after-intent','after-move','after-written']){
 const output=path.join(root,mark)
 const call={...task,output}
 cli(call,mark)
 const job=cli({op:'history'})[0]
 const count=['after-move','after-written','after-intent'].includes(mark)?1:0
 assert.equal(job.added,count)
 assert.equal(job.status,'interrupted')
 assert.equal(files(output).length,count)
 const retry=cli({...call,requestId:mark})
 assert.equal(retry.added,2-count)
 assert.equal(retry.reused,count)
 const same=cli({...call,requestId:mark})
 assert.equal(same.id,retry.id)
 assert.equal(files(output).length,2)
 const stored=cli({op:'resume',id:retry.id})
 assert.deepEqual(stored.files,call.files)
 const events=cli({op:'events',id:retry.id})
 assert.equal(events.at(-1).data.status,'review')
 assert.deepEqual(cli({op:'events',id:retry.id,after:events[0].seq}),events.slice(1))
 assert(!JSON.stringify(events).includes(root))
 console.log('PASS',mark,'committed',count,'retry',retry.added)
}
const dir=path.join(root,'冲突')
const conflict={...task,output:dir}
cli(conflict,'after-intent')
const original='用户自建的不同文件'
const name=path.join(dir,'001_林知夏.pdf')
fs.writeFileSync(name,original,{flag:'wx'})
const recovery=cli({op:'history'})[0]
assert.equal(recovery.added,0)
const rerun=cli(conflict)
assert.equal(rerun.status,'review')
assert.equal(fs.readFileSync(name,'utf8'),original)
cli({op:'forget',id:rerun.id})
assert(!cli({op:'history'}).some(b=>b.id===rerun.id))
assert(fs.existsSync(name))
console.log('PASS conflict + forget')
if(process.argv.includes('--large')){
 const file=path.join(root,'1000.csv'),control=path.join(root,'control')
 const records=Array.from({length:1000},(_,i)=>String(i+1).padStart(4,'0')+',成员'+i+',示例组,教室')
 fs.writeFileSync(file,'\ufeff编号,姓名,单位,报到地点\r\n'+records.join('\r\n'))
 const call={...task,output:path.join(root,'large'),files:[file]}
 const child=spawn(binary,[root],{windowsHide:true,env:{...process.env,OFFICEFLOW_CONTROL:control}})
 let stdout='',requested=false
 child.stderr.setEncoding('utf8').on('data',s=>{
   if(!requested&&s.includes('PROGRESS ')&&s.includes('"total":1000')){
     requested=true;fs.writeFileSync(control,'cancel')
   }
 })
 child.stdout.setEncoding('utf8').on('data',s=>stdout+=s)
 child.on('close',()=>{
   assert(requested)
   assert.match(JSON.parse(stdout).error,/停止/)
   const history=cli({op:'history'})
   assert.equal(history[0].status,'interrupted')
   const start=Date.now()
   const final=cli({...call,requestId:'resume-1000'})
   assert.equal(final.added+final.reused,1000)
   assert.equal(final.status,'done')
   assert.equal(files(call.output).length,1000)
   console.log('PASS 1000 cancelled + resumed in',Date.now()-start,'ms')
 })
 child.stdin.end(JSON.stringify(call)+'\n')
}
