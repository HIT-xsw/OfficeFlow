'use strict'
const {spawn,spawnSync} = require('node:child_process')
const fs = require('node:fs'), path = require('node:path'), assert = require('node:assert/strict')
const engine = path.resolve(process.argv[2] || path.join(__dirname,'../bin/engine/OfficeFlow.Engine.exe'))
const base = path.resolve(process.env.OFFICEFLOW_TEST_DIR || path.join(__dirname,'../artifacts'))
fs.mkdirSync(base,{recursive:true})
const data = fs.mkdtempSync(path.join(base,'control-'))
const control = path.join(data,'command'), output = path.join(data,'result')
const source = path.join(data,'sample.csv')
const roster = '\ufeff编号,姓名,单位,报到地点\r\n001,示例,部门,大厅'
fs.writeFileSync(source,roster)
const task = {op:'run', files:[source], output, action:'notice', options:{engine:'builtin'}}
function check(command) {
  fs.writeFileSync(control,'pause')
  const child = spawn(engine,[data],{windowsHide:true,env:{...process.env,OFFICEFLOW_CONTROL:control}})
  let stdout='',stderr='',observed=false
  child.stdout.setEncoding('utf8').on('data',s=>stdout+=s)
  child.stderr.setEncoding('utf8').on('data',s=>{
    stderr+=s
    if (!observed && stderr.includes('\n')) {
      const progress=JSON.parse(stderr.split('\n')[0].replace(/^PROGRESS /,''))
      assert.equal(progress.step,'已暂停')
      observed=true
      if(command==='resume')fs.unlinkSync(control)
      else fs.writeFileSync(control,'cancel')
    }
  })
  child.stdin.end(JSON.stringify(task)+'\n')
  return new Promise((resolve,reject)=>{
    const timeout=setTimeout(()=>{child.kill();reject(Error('control timeout'))},30000)
    child.on('error',reject)
    child.on('close',code=>{
      clearTimeout(timeout)
      try{assert.equal(code,0);assert(observed);resolve(JSON.parse(stdout))}catch(e){reject(e)}
    })
  })
}
;(async()=>{
  const a=await check('cancel')
  assert(!a.ok && a.error.includes('已停止'))
  assert.deepEqual(fs.readdirSync(output),[])
  const history=JSON.parse(spawnSync(engine,[data],{input:'{"op":"history"}\n',encoding:'utf8',windowsHide:true}).stdout).result
  assert.equal(history[0].status,'interrupted')
  assert.equal(history[0].added,0)
  const b=await check('resume')
  assert(b.ok);assert.equal(b.result.added,1)
  assert.equal(fs.readFileSync(source,'utf8'),roster)
  console.log('PASS pause, cancel, history, resume and original input')
})().catch(err=>{console.error(err);process.exitCode=1})
