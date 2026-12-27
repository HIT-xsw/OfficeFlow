'use strict'
const { _electron }=require('playwright')
const fs=require('node:fs'), path=require('node:path'), assert=require('node:assert/strict')
const root=path.resolve(__dirname,'..')
const binary=process.argv[2]?path.resolve(process.argv[2]):null
const tools=require('../desktop/tools.json').tools
const sandbox=fs.mkdtempSync(path.join(root,'artifacts','edition-'))
const start=Date.now()
async function main(){
 const env={...process.env,OFFICEFLOW_SANDBOX:sandbox}
 delete env.ELECTRON_RUN_AS_NODE
 const app=await _electron.launch({executablePath:binary||require('electron'),args:[...(binary?[]:[root]),'--test-session','--disable-background-networking','--disable-gpu'],env,timeout:60000})
 try{
  const page=await app.firstWindow()
  page.setDefaultTimeout(25000)
  const errors=[]
  page.on('pageerror',err=>errors.push(err.message))
  await page.waitForSelector('.scene')
  await app.evaluate(({dialog,session})=>{
    // No outbound renderer traffic is needed for any of the following steps.
    session.defaultSession.webRequest.onBeforeRequest({urls:['https://*/*','http://*/*']},(_r,done)=>done({cancel:true}))
    dialog.showMessageBox=async()=>({response:1})
  })
  const info=await page.evaluate(()=>window.office.info())
  assert(info.engine)
  if(process.argv[3]==='full'){
    assert.equal(info.edition,'完整离线版')
    assert(info.components.every(c=>c.shipped))
  }
  if(process.argv[3]==='lite'){
    assert.equal(info.edition,'轻量版')
    assert(info.components.every(c=>!c.shipped))
  }
  const peak=await app.evaluate(({app})=>app.getAppMetrics().reduce((acc,item)=>acc+item.memory.workingSetSize,0))
  console.log('ready',info.edition,info.version,(Date.now()-start)+' ms',Math.round(peak/1024)+' MiB working set')
  const click=async label=>page.getByRole('button',{name:label,exact:true}).first().click()
  await click('全部工具')
  const tiles=page.locator('.tools-grid .tool')
  assert.equal(await tiles.count(),Object.keys(tools).length)
  for(const [i,t] of Object.values(tools).entries()){
    await tiles.nth(i).evaluate(button=>button.click())
    assert.equal(await page.locator('.task h1').innerText(),t.title)
    assert(await page.getByRole('button',{name:'开始处理'}).count())
    assert(await page.evaluate(()=>document.querySelector('.scroll').scrollWidth<=document.querySelector('.scroll').clientWidth+1),t.title+' overflow')
    await page.locator('.rail nav button').nth(1).evaluate(button=>button.click())
    if(i%10===9)console.log('forms',i+1)
  }
  await click('工作台')
  await click('体验示例')
  await page.waitForSelector('.chosen')
  await click('预览表头与前 14 行')
  await page.waitForSelector('.table-wrap td')
  await click('开始处理')
  await page.waitForSelector('.result-line')
  await click('运行详情')
  await page.waitForSelector('.mapping')
  await page.reload()
  await page.waitForSelector('.record')
  await page.locator('.record').first().click()
  await click('恢复任务设置')
  await page.waitForSelector('.chosen')
  await click('开始处理')
  await page.getByText('复用 2 份').waitFor()
  await click('清除记录')
  await page.waitForFunction(()=>document.querySelectorAll('.record').length===1)
  assert.equal(await page.locator('.record').count(),1)
  assert.deepEqual(errors,[])
  console.log('PASS',Object.keys(tools).length,'forms, input preview, reconnect, recover, reuse, history removal')
 }finally{await app.close()}
}
main().catch(e=>{console.error(e);process.exitCode=1})
