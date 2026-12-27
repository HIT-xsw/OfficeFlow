'use strict'
// node tests/workflow-pipeline.cjs [path/to/OfficeFlow.exe]
// Without an executable, stage the current dist + desktop + published engine
// under a private temp folder. Override OFFICEFLOW_ENGINE_DIR when needed.
const {_electron}=require('playwright')
const {unzipSync}=require('fflate')
const assert=require('node:assert/strict')
const fs=require('node:fs')
const p=require('node:path')
const os=require('node:os')
const root=p.resolve(__dirname,'..')

function target(scratch) {
  if(process.argv[2]) {
    const executablePath=fs.realpathSync(p.resolve(process.argv[2]))
    assert.equal(p.basename(executablePath).toLowerCase(),'officeflow.exe')
    return {executablePath,args:[]}
  }
  const app=p.join(scratch,'app')
  const engine=process.env.OFFICEFLOW_ENGINE_DIR||p.join(root,'bin',fs.existsSync(p.join(root,'bin/rc/OfficeFlow.Engine.exe'))?'rc':'engine')
  for(const name of ['package.json','desktop','dist']) fs.cpSync(p.join(root,name),p.join(app,name),{recursive:true})
  fs.cpSync(engine,p.join(app,'bin/engine'),{recursive:true})
  return {executablePath:require('electron'),args:[app]}
}
function allFiles(dir) {
  return fs.readdirSync(dir,{withFileTypes:true,recursive:true}).filter(v=>v.isFile()).map(v=>p.join(v.parentPath,v.name)).sort()
}
async function exercise(app,page,scratch) {
  page.setDefaultTimeout(15000)
  const inputs=p.join(scratch,'样例 输入'),output=p.join(scratch,'成品 目录')
  fs.mkdirSync(inputs)
  fs.mkdirSync(output)
  const contents=['甲组虚构数据','乙组虚构数据','应当被跳过']
  const files=['第一份.txt','第二份.txt','第三份.md'].map((name,i)=>{
    const file=p.join(inputs,name)
    fs.writeFileSync(file,contents[i],{flag:'wx'})
    return file
  })
  // Substitute only native OS selection. The unmodified renderer, preload,
  // permissions, runner and engine process the real local files.
  await app.evaluate(({dialog},{files,output})=>{
    dialog.showOpenDialog=async (_win,options)=>({
      canceled:false,filePaths:options.properties.includes('openDirectory')?[output]:files,
    })
  },{files,output})
  const button=name=>page.getByRole('button',{name,exact:true})
  const add=async action=>{
    await button('添加工具').click()
    await page.locator('[data-tool="'+action+'"]').click()
    await page.locator('[data-action="'+action+'"]').waitFor()
  }
  await page.getByRole('navigation').getByRole('button',{name:'工作流',exact:true}).click()
  const upload=page.locator('input[type=file]')
  const recipe=fs.readFileSync(p.join(root,'templates/community/sources/page-images.officeflow.json'))
  await upload.setInputFiles({name:'demo.officeflow.json',mimeType:'application/json',buffer:recipe})
  await page.locator('[data-action="pdfImages"]').waitFor()
  const invalid=JSON.parse(recipe)
  invalid.nodes[0].options.files=files
  await upload.setInputFiles({name:'bad.json',mimeType:'application/json',buffer:Buffer.from(JSON.stringify(invalid))})
  await page.locator('.ofw-toast').filter({hasText:/非法参数|不允许/}).waitFor()
  assert.equal(await page.locator('.react-flow__node').count(),2)
  assert.deepEqual(fs.readdirSync(output),[])

  await button('新建多步流程').click()
  await add('rename')
  await page.getByLabel('文件名前缀').fill('虚构组')
  await page.locator('.ofp-rule summary').click()
  await page.getByLabel('按文件筛选').selectOption('extension')
  await page.locator('.ofp-rule select').nth(1).selectOption('txt')
  await add('classify')
  await page.locator('.ofp-rule summary').click()
  await page.getByLabel('逐个文件处理').check()
  await page.getByLabel('最多处理几个文件').fill('2')
  await add('zip')
  await page.locator('.react-flow__edge').nth(1).waitFor({state:'attached'})
  assert.equal(await page.locator('.react-flow__edge').count(),2)
  await button('配置运行').click()
  await page.locator('.upload').click()
  await page.locator('.chosen').waitFor()
  await page.locator('.pick').filter({hasText:'选择结果文件夹'}).click()
  await page.locator('.pick').filter({hasText:'成品 目录'}).waitFor()

  // Attempt invalid plans separately at the IPC boundary, including one with
  // a valid graph and too many matched files for the first iteration.
  const invalidPlans=[
    [{action:'officePdf',options:{}}], [{action:'archive',options:{}}],
    [{action:'zip',options:{flowEach:{limit:2}}}], [{action:'zip',options:{output}}],
    Array.from({length:24},()=>({action:'rename',options:{}})),
  ]
  const rejected=await page.evaluate(async ({files,output,bad})=>{
    const invoke=async (pipeline,options={})=>{
      try {await window.office.task({op:'run',action:'rename',files,output,pipeline,options});return ''}
      catch(error) {return error.message}
    }
    const failures=[]
    for(const pipeline of bad) failures.push(await invoke(pipeline))
    failures.push(await invoke([],{flowEach:{limit:2}}))
    return failures
  },{files,output,bad:invalidPlans})
  const expected=[/格式/,/工具/,/逐个/,/对话框/,/太长/,/循环上限/]
  rejected.forEach((msg,i)=>assert.match(msg,expected[i]))
  assert.deepEqual(fs.readdirSync(output),[])
  await button('开始处理').click()
  await page.locator('.result-line').waitFor({timeout:90000})
  const body=await page.locator('body').innerText()
  assert.match(body,/共执行 4 个任务/)
  assert.match(body,/过滤 1 份/)
  const dirs=fs.readdirSync(output).filter(name=>/^[0-9]{2}-/.test(name)).sort()
  assert.deepEqual(dirs,['01-批量重命名','02-按类型分类','03-文件打包'])
  const [first,second,third]=dirs.map(dir=>allFiles(p.join(output,dir)))
  const names=['虚构组001.txt','虚构组002.txt']
  assert.deepEqual(first.map(file=>p.basename(file)),names)
  assert.deepEqual(second.map(file=>p.basename(file)),names)
  assert.deepEqual(second.map(file=>p.relative(p.join(output,dirs[1]),file).split(p.sep)[0]),['0001','0002'])
  assert.equal(third.length,1)
  const entries=unzipSync(fs.readFileSync(third[0]))
  assert.deepEqual(Object.keys(entries).sort(),names)
  for(const [i,name] of names.entries()) {
    assert.equal(Buffer.from(entries[name]).toString('utf8'),contents[i])
    assert.equal(fs.readFileSync(second[i],'utf8'),contents[i])
  }
  assert.deepEqual(files.map(file=>fs.readFileSync(file,'utf8')),contents)
  console.log('PASS desktop pipeline | import + create, filter 3→2, two iterations, ZIP contents, 6 IPC rejections')
}
async function main() {
  const home=fs.realpathSync(process.env.OFFICEFLOW_TEST_DIR||os.tmpdir())
  const scratch=fs.mkdtempSync(p.join(home,'ofpipe-'))
  const sandbox=p.join(scratch,'profile')
  fs.mkdirSync(sandbox)
  const env={...process.env,OFFICEFLOW_SANDBOX:sandbox,APPDATA:sandbox,LOCALAPPDATA:sandbox,TEMP:sandbox,TMP:sandbox}
  delete env.ELECTRON_RUN_AS_NODE
  delete env.OFFICEFLOW_PORTABLE
  let app,page
  try {
    const launch=target(scratch)
    app=await _electron.launch({...launch,args:[...launch.args,'--test-session','--disable-gpu','--disable-background-networking','--user-data-dir='+sandbox],env,timeout:60000})
    page=await app.firstWindow({timeout:30000})
    const errors=[]
    page.on('pageerror',e=>errors.push(e.message))
    const safe=await app.evaluate(({app,BrowserWindow},dir)=>app.getPath('userData')===dir &&
      app.getPath('sessionData')===dir && BrowserWindow.getAllWindows().every(w=>!w.isVisible()),sandbox)
    assert(safe,'必须使用独立、隐藏的测试窗口')
    await exercise(app,page,scratch)
    assert.deepEqual(errors,[])
  } catch(e) {
    if(page) console.error((await page.locator('body').innerText()).slice(-550))
    throw e
  } finally {
    if(app) await app.close()
    assert.equal(p.dirname(fs.realpathSync(scratch)),home)
    assert.match(p.basename(scratch),/^ofpipe-\w{6}$/)
    fs.rmSync(scratch,{recursive:true,maxRetries:4,retryDelay:200})
  }
}
main().catch(e=>{console.error(e.message);process.exitCode=1})
