'use strict'
const { app, BrowserWindow, dialog, ipcMain, shell, net, nativeImage }=require('electron')
const path=require('node:path')
const fs=require('node:fs')
const {spawn}=require('node:child_process')
const {pathToFileURL}=require('node:url')
const debug=process.argv.includes('--test-session')&&process.env.OFFICEFLOW_SANDBOX
if(debug)app.setPath('userData',path.resolve(debug))
if((process.env.OFFICEFLOW_PORTABLE==='1'||fs.existsSync(path.join(path.dirname(process.execPath),'portable.flag')))&&!debug){
  const data=path.join(path.dirname(process.execPath),'UserData')
  fs.mkdirSync(data,{recursive:true});app.setPath('userData',data)
}
const base=path.resolve(__dirname,'..')
const entry=path.join(base,'dist','index.html'), page=pathToFileURL(entry).href
const exe=path.join(base,'bin','engine','OfficeFlow.Engine.exe')
let win,active=false
const grants=new Set(),openFolders=new Set(),examples=new Map()
const runner=require('./runner.cjs')
const {Components}=require('./components.cjs')
const modules=new Components(base,app.getPath('userData'))
let stopped=false,signalState=''
function broadcast(step,index,total){if(win&&!win.isDestroyed())win.webContents.send('progress',{step,index,total})}
const root=()=>path.join(app.getPath('userData'),'runs')
const grant=p=>{ if(typeof p==='string'&&p)grants.add(path.resolve(p).toLowerCase());return p }
const authorized=p=>typeof p==='string'&&p&&grants.has(path.resolve(p).toLowerCase())
function check(p){if(!authorized(p))throw Error('请通过本机文件选择器重新指定文件或目录。');return p}

let controlFile
async function callEngine(data){
  const env=await modules.prepare(data,broadcast)
  if(data.op==='run'&&stopped)throw Error('任务已停止。')
  if(!fs.existsSync(exe))throw Error('找不到文档引擎，请检查安装目录。')
  return new Promise((resolve,reject)=>{
    controlFile=data.op==='run'?path.join(root(),'.run-'+require('node:crypto').randomUUID()):undefined
    if(controlFile&&signalState==='pause'){fs.mkdirSync(root(),{recursive:true});fs.writeFileSync(controlFile,'pause')}
    const worker=spawn(exe,[root()],{stdio:['pipe','pipe','pipe'],windowsHide:true,cwd:path.dirname(exe),env:{...process.env,...env,OFFICEFLOW_TEST_MODE:'0',OFFICEFLOW_CONTROL:controlFile||''}})
    let out='',err=''

    worker.stdout.setEncoding('utf8');worker.stderr.setEncoding('utf8')
    worker.stdout.on('data',x=>{out+=x})
    let pending=''
    worker.stderr.on('data',x=>{
      pending+=x
      const lines=pending.split(/\r?\n/);pending=lines.pop()
      for(const line of lines){
        if(line.startsWith('PROGRESS ')){try{win.webContents.send('progress',JSON.parse(line.slice(9)))}catch{}}
        else err=(err+line).slice(-800)
      }
    })
    worker.on('error',reject)
    worker.stdin.on('error',()=>{})
    worker.on('close',()=>{

      if(controlFile){try{fs.rmSync(controlFile,{force:true})}catch{}controlFile=undefined}
      try {
        const reply=JSON.parse(out.trim().split(/\r?\n/).pop())
        if(reply.ok)resolve(reply.result)
        else reject(Error(reply.error||'处理失败，请核对输入文件。'))
      }catch {reject(Error('引擎未正常返回。请在任务记录中检查结果。'+err.slice(-140)))}
    })
    worker.stdin.end(JSON.stringify(data)+'\n')
  })
}
function register(channel,fn) {
  ipcMain.handle(channel,async(event,...args)=>{
    if(!win||event.senderFrame!==win.webContents.mainFrame||event.senderFrame.url!==page)throw Error('无法验证窗口来源。')
    try{return {ok:true,value:await fn(...args)}}catch(e){return {ok:false,error:e.message}}
  })
}
function noteOutput(job){
  if(!job?.output)return
  const folder=path.resolve(job.output)
  openFolders.add(folder)
  for(const i of job.items||[]){
    if(!i.file)continue
    const fp=path.resolve(folder,i.file)
    if(fp.startsWith(folder+path.sep))openFolders.add(path.dirname(fp))
  }
}
function bind(){
  register('control',cmd=>{
    if(!active||!['pause','resume','cancel'].includes(cmd))return false
    signalState=cmd;if(cmd==='cancel')stopped=true
    if(!controlFile)return true
    fs.mkdirSync(root(),{recursive:true})
    if(cmd==='resume')fs.rmSync(controlFile,{force:true})
    else fs.writeFileSync(controlFile,cmd)
    return true
  })
  register('select',async(kind,exts,multi)=>{
    const isDir=kind==='directory'
    const v=await dialog.showOpenDialog(win,{title:isDir?'选择文件夹':'选择本地文件',properties:isDir?['openDirectory','createDirectory']:multi?['openFile','multiSelections']:['openFile'],
      filters:!isDir&&Array.isArray(exts)&&exts.length?[{name:'支持的文件',extensions:exts.filter(x=>/^[a-z0-9]+$/i.test(x))}]:[]})
    return v.filePaths.map(grant)
  })
  register('show',async p=>{
    if(!openFolders.has(p)&&!authorized(p))throw Error('请从任务记录中打开文件夹。')
    if(!fs.statSync(p).isDirectory())throw Error('不是可访问的目录。')
    const err=await shell.openPath(p)
    if(err)throw Error(err)
  })
  register('info',()=>({edition:modules.edition(),components:modules.list(),version:app.getVersion(),runtime:process.versions.electron,engine:fs.existsSync(exe),data:root(),
    office:['WINWORD','EXCEL','POWERPNT'].map(n=>fs.existsSync(path.join(process.env.ProgramFiles||'C:\\Program Files','Microsoft Office','root','Office16',n+'.EXE'))),
    libre:['ProgramFiles','ProgramFiles(x86)'].some(k=>process.env[k]&&fs.existsSync(path.join(process.env[k],'LibreOffice','program','soffice.exe')))}))
  register('task',async req=>{
    for(let i=0;active==='history'&&i<600;i++)await new Promise(resolve=>setTimeout(resolve,50))
    if(active)throw Error('当前批次仍在运行，请稍后重试。')
    if(!req||!['example','run','history','undo','repair','table','pdfPreview','artPreview','component','resume','events','forget','source','diagnostic'].includes(req.op))throw Error('不支持的命令。')
    active=req.op;stopped=false;signalState=''
    try{
      if(req.op==='component'){
        const key=req.key
        if(req.method==='rollback')modules.rollback(key)
        else if(req.method==='download'){
          const confirm=await dialog.showMessageBox(win,{type:'question',message:'从官方分发地址下载此组件？',detail:'只请求所选的组件文件，不上传工作区数据。下载后验证摘要。',buttons:['取消','下载'],cancelId:0,defaultId:0})
          if(confirm.response===1)await modules.install(key,null,net.fetch.bind(net),broadcast)
        }else if(req.method==='bundled'){
          await modules.install(key,modules.media,null,broadcast)
        }else{
          const pick=await dialog.showOpenDialog(win,{properties:['openDirectory'],title:'选择存有原始组件的 packs 目录'})
          if(pick.filePaths[0])await modules.install(key,pick.filePaths[0],null,broadcast)
        }
        return modules.list()
      }
      if(['events','forget','resume','diagnostic','source'].includes(req.op)){
        if(!/^[a-f0-9]{32}$/.test(req.id))throw Error('批次编号无效。')
        if(req.op==='events')return callEngine({op:'events',id:req.id,after:req.after||0})
        if(req.op==='forget'){
          const ask=await dialog.showMessageBox(win,{type:'question',message:'清除此批次记录和参数快照？',detail:'原件和输出文件保留，之后无法恢复或撤销此批次。',buttons:['取消','清除记录'],defaultId:0,cancelId:0})
          return ask.response===1?await callEngine({op:'forget',id:req.id}):null
        }
        if(req.op==='diagnostic'){
          const events=await callEngine({op:'events',id:req.id})
          const text=JSON.stringify({version:app.getVersion(),os:process.platform,arch:process.arch,events:events.map(e=>({sequence:e.seq,state:e.data.status,index:e.data.index,total:e.data.total}))},null,2)
          const ask=await dialog.showMessageBox(win,{message:'导出本地诊断记录？',detail:'仅包含版本、平台、步骤序号、状态和进度。预览首段：\n'+text.slice(0,420),buttons:['取消','另存为'],defaultId:0,cancelId:0})
          if(ask.response===1){const pick=await dialog.showSaveDialog(win,{defaultPath:'OfficeFlow-diagnostic.json'});if(pick.filePath)fs.writeFileSync(pick.filePath,text,{flag:'wx'})}
          return null
        }
        const saved=await callEngine({op:'resume',id:req.id})
        if(req.op==='source'){
          const file=saved.files.find(p=>p===req.path)
          if(!file)throw Error('该批次没有这个来源。')
          if(/\.pdf$/i.test(file))return await callEngine({op:'pdfPreview',files:[file],options:{pages:String(Math.max(1,parseInt(req.page)||1))}})
          if(/\.(png|jpg|jpeg|bmp)$/i.test(file)){
            const image=nativeImage.createFromPath(file)
            if(image.isEmpty())throw Error('未能读取图片。')
            return {pages:[{image:image.resize({width:1000}).toDataURL(),page:1}]}
          }
          shell.showItemInFolder(file);return null
        }
        const config=saved.recipe||{action:saved.action,files:saved.files,options:saved.options,output:saved.output,template:saved.template,folder:saved.folder,auxFiles:saved.auxFiles,logo:saved.logo}
        const changed=saved.inputVersion!==await runner.snapshot(config)
        if(changed)delete config.options.rowEdits
        const ask=await dialog.showMessageBox(win,{type:'question',message:'恢复这次任务的选择和参数？',detail:(changed?'检测到变更，旧补填将被清空。请核对再运行。\n':'')+config.files.slice(0,3).join('\n')+'\n输出到 '+config.output,buttons:['取消','恢复到表单'],defaultId:0,cancelId:0})
        if(ask.response!==1)return null
        for(const p of [...config.files,...config.auxFiles||[],config.folder,config.template,config.logo,config.output])grant(p)
        return config
      }
      if(req.op==='table')return await callEngine({op:'table',path:check(req.path)})
      if(req.op==='history'){const jobs=await callEngine({op:'history'});jobs.forEach(noteOutput);return jobs}
      if(req.op==='undo'){
        if(!/^[a-f0-9]{32}$/.test(req.id))throw Error('批次编号无效。')
        const {files,kept}=await callEngine({op:'previewUndo',id:req.id})
        const lines=files.slice(0,7).join('\n')
        const details=[lines,files.length>7?'另有 '+(files.length-7)+' 份，完整清单见处理结果。':'','保留原件和已改动、占用或被后续批次复用的文件。当前需保留 '+kept.length+' 份。'].filter(Boolean).join('\n')
        const confirm=await dialog.showMessageBox(win,{type:'question',title:'撤销该批次',message:'将 '+files.length+' 份文件移入 .officeflow-undo 子目录？',detail:details,buttons:['取消','撤销该批次'],defaultId:0,cancelId:0})
        if(confirm.response!==1)return null
        return await callEngine({op:'undo',id:req.id})
      }
      if(req.op==='repair'){
        const sample=examples.get(req.example)
        if(!sample||!sample.fix)throw Error('当前示例已处理或不支持自动补齐。')
        const dir=sample.example
        const p=path.join(dir,'补正名单.csv')
        if(sample.folder){
          fs.copyFileSync(path.join(sample.folder,'001_照片.png'),path.join(sample.folder,'017_照片.png'),fs.constants.COPYFILE_EXCL)
        }else if(sample.files.length>1){
          const ready=path.join(dir,'二部月报_补正.csv')
          fs.writeFileSync(ready,'\uFEFF单据编号,部门,项目,金额\r\n0009,二部,退款,-80\r\n0010,二部,快递费,80',{flag:'wx'})
          sample.files[1]=grant(ready)
        }else{
          fs.writeFileSync(p,'\uFEFF编号,姓名,单位,报到地点\r\n001,林知夏,教务处,一楼报告厅\r\n002,陈鸣,教学研究中心,西楼 206 室\r\n003,方圆,图书馆,东楼 302 室',{flag:'wx'})
          sample.files=[grant(p)]
        }
        sample.fix='';return sample
      }
      if(!Object.hasOwn(runner.tools,req.action))throw Error('未知工具。')
      if(req.op==='example'){
        const sample=await callEngine({op:'example',action:req.action})
        for(const f of [...sample.files,sample.folder,sample.output,sample.template,sample.example])grant(f)
        examples.set(sample.example,sample)

        return sample
      }
      const files=req.files.map(check)
      if(!files.length)throw Error('请先选择输入文件。')
      if(req.auxFiles)req.auxFiles.forEach(check)
      if(req.logo)check(req.logo)
      if(req.op==='artPreview'||req.op==='pdfPreview'){
        const allowed=req.op==='pdfPreview'?['pdfPages','pdfRotate','pdfSplit','pdfMerge','pdfCompress','pdfPpt','pdfExcel','pdfWord','pdfImages']:['photo','resize','imageWatermark','pdfWatermark','recipientMark']
        if(!allowed.includes(req.action))throw Error('当前任务不支持预览')
        return await callEngine({op:req.op,files:files.slice(0,1),options:req.options,action:req.action,logo:req.logo,auxFiles:req.auxFiles})
      }
      const options=typeof req.options==='object'&&req.options?{...req.options}:{}
      if(options.templateText&&/\.docx$/i.test(options.templateText))throw Error('文档模板请使用文件选择按钮载入。')
      const f=options.rowFilter
      if(f)options.row_filter={field:f.column,operator:f.op==='notEmpty'?'not_empty':f.op,value:f.value}
      const payload={op:'run',action:req.action,files,output:check(req.output),options}
      for(const field of ['folder','template'])if(req[field])payload[field]=check(req[field])
      if(req.auxFiles)payload.auxFiles=req.auxFiles
      if(req.logo)payload.logo=req.logo
      if(req.pipeline)payload.pipeline=req.pipeline
      payload.requestId=req.requestId
      const result=await runner.execute(payload,async task=>{const job=await callEngine(task);noteOutput(job);return job},broadcast,()=>stopped)
      return result
    }finally{active=false}
  })
}
function create(){
  win=new BrowserWindow({width:1310,height:876,minWidth:1000,minHeight:690,show:false,backgroundColor:'#f6f8f9',autoHideMenuBar:true,
    title:'纸舟 OfficeFlow',icon:path.join(base,'dist','logo.png'),
    webPreferences:{preload:path.join(__dirname,'preload.cjs'),nodeIntegration:false,sandbox:true,contextIsolation:true,webSecurity:true,backgroundThrottling:!debug}})
  win.setMenu(null)
  win.webContents.setWindowOpenHandler(()=>({action:'deny'}))
  win.webContents.on('will-navigate',e=>e.preventDefault())
  win.webContents.session.setPermissionRequestHandler((_w,_p,cb)=>cb(false))
  win.on('close',e=>{
    if(active&&!debug){e.preventDefault();dialog.showMessageBox(win,{message:'当前任务尚未完成',detail:'为保护输出，请等待本次处理结束后再关闭窗口。'})}
  })
  win.once('ready-to-show',()=>{if(!debug)win.show()})
  win.loadFile(entry)
}
if(!app.requestSingleInstanceLock())app.quit()
else {
 app.on('second-instance',()=>{if(win){win.restore();win.focus()}})
 app.whenReady().then(()=>{bind();create()})
 app.on('window-all-closed',()=>app.quit())
}
