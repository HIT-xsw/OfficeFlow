'use strict'
const {_electron}=require('playwright')
const fs=require('node:fs'),path=require('node:path'),os=require('node:os'),assert=require('node:assert/strict')
const binary=path.resolve(process.argv[2]||'artifacts/full/OfficeFlow-win-x64/OfficeFlow.exe')
const sandbox=fs.mkdtempSync(path.join(os.tmpdir(),'of-complete-'))
const env={...process.env,OFFICEFLOW_SANDBOX:sandbox}
for(const key of ['ELECTRON_RUN_AS_NODE','OFFICEFLOW_SOFFICE','OFFICEFLOW_OCR','OFFICEFLOW_NODE'])delete env[key]
async function main(){
 const app=await _electron.launch({executablePath:binary,env,args:['--test-session','--disable-background-networking','--disable-gpu'],timeout:60000})
 try{
  await app.evaluate(({session})=>session.defaultSession.webRequest.onBeforeRequest({urls:['http://*/*','https://*/*']},(_r,done)=>done({cancel:true})))
  const page=await app.firstWindow()
  await page.waitForSelector('.scene')
  const info=await page.evaluate(()=>window.office.info())
  assert.equal(info.edition,'完整离线版')
  assert(info.components.every(c=>c.shipped))
  assert(!info.components.find(c=>c.id==='office').ready)
  const start=Date.now()
  const result=await page.evaluate(async()=>{
    const c=window.office
    let sample
    for(let i=0;i<100&&!sample;i++){
      try{sample=await c.task({op:'example',action:'notice'})}
      catch(e){if(!e.message.includes('当前批次仍在运行'))throw e;await new Promise(r=>setTimeout(r,120))}
    }
    if(!sample)throw Error('initial history read timeout')
    const job=await c.task({op:'run',action:'officePdf',files:[sample.template],output:sample.output,options:{engine:'builtin'}})
    return {job,components:(await c.info()).components}
  })
  console.log('first conversion incl. component prep ms',Date.now()-start)
  assert(result.components.every(c=>c.ready))
  assert.equal(result.job.added,1,JSON.stringify(result.job.items))
  const pdf=path.join(result.job.output,result.job.items[0].file)
  assert.equal(fs.readFileSync(pdf).subarray(0,5).toString(),'%PDF-')
  const installation=JSON.parse(fs.readFileSync(path.join(sandbox,'components','office.json')))
  assert(fs.existsSync(path.join(sandbox,'components',installation.dir,'program','soffice.exe')))
  if(process.argv[3]){
    const source=path.resolve(process.argv[3])
    await app.evaluate(({dialog},file)=>{dialog.showOpenDialog=async()=>({canceled:false,filePaths:[file]})},source)
    const data=await page.evaluate(async output=>{
      const c=window.office,files=await c.select('file',['png'],false)
      return c.task({op:'run',action:'ocr',files,output,options:{language:'offline'}})
    },result.job.output)
    assert.equal(data.added,1,JSON.stringify(data.items))
    const out=data.items.find(i=>i.file)
    const txt=fs.readFileSync(path.join(data.output,out.file),'utf8')
    assert(txt.includes('0007')&&txt.includes('1280.50')&&txt.includes('-80.00'),txt)
    console.log('PASS packaged Electron as local OCR runtime')
  }
  console.log('PASS bundled Office activation and conversion in a fresh application profile')
 }finally{await app.close()}
}
main().catch(e=>{console.error(e);process.exitCode=1})
