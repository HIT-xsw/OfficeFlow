'use strict'
const fs=require('node:fs'),path=require('node:path'),os=require('node:os')
const {spawn}=require('node:child_process')
const {createHash,randomUUID}=require('node:crypto')
const {Readable}=require('node:stream')
const {pipeline}=require('node:stream/promises')
const packs={
  office:{title:'Office 文档转换',version:'26.8.4',files:[
    ['LibreOffice_26.8.4_Win_x86-64.msi','ee44cbdb322e78eb730ccc4f6a3363443f71918b8ac7970dd3297a44da4588db',
      'https://download.documentfoundation.org/libreoffice/stable/26.8.4/win/x86_64/LibreOffice_26.8.4_Win_x86-64.msi']]},
  ocr:{title:'中文与英文识别',version:'6.1.2',files:[
    ['tesseract-core-lstm.wasm.js','775a35df6f2ae100e02609443e6bd5cafcd07983dd6175454ca4a432a7730687',
      'https://cdn.jsdelivr.net/npm/tesseract.js-core@6.1.2/tesseract-core-lstm.wasm.js'],
    ['chi_sim.traineddata.gz','b8a23f10c7de500891eb458a8adc9cc58ab7f242f08b7d149f5e9aea4ad5db7c',
      'https://cdn.jsdelivr.net/npm/@tesseract.js-data/chi_sim@1.0.0/4.0.0_best_int/chi_sim.traineddata.gz'],
    ['eng.traineddata.gz','45b4cb346724ac1774f1c36f42f182b887bcdb28ebe63e6fff90ac41f3fcff91',
      'https://cdn.jsdelivr.net/npm/@tesseract.js-data/eng@1.0.0/4.0.0_best_int/eng.traineddata.gz']]}
}
async function verify(file,expected){
  const hash=createHash('sha256')
  for await (const chunk of fs.createReadStream(file))hash.update(chunk)
  if(hash.digest('hex')!==expected)throw Error('组件校验不符，未启用 '+path.basename(file))
}
function extract(source,dir){
  return new Promise((resolve,reject)=>{
    const exe=path.join(process.env.SystemRoot,'System32','msiexec.exe')
    const child=spawn(exe,['/a',source,'/qn','/norestart','TARGETDIR='+dir],{windowsHide:true,stdio:'ignore'})
    child.once('error',reject)
    child.once('exit',code=>code===0?resolve():reject(Error(code===1618?'Windows 正在安装其他程序，请待其完成后重试。':'无法展开转换组件（'+code+'），请检查临时目录路径、空间和 Windows Installer。')))
  })
}
class Components{
  constructor(base,data){
    this.media=path.join(base,'packs')
    this.root=path.join(data,'components')
  }
  shipped(key){return packs[key].files.every(([name])=>this.intact(key,this.media,name))}
  intact(key,folder,name){
    try{
      const file=path.join(folder,name)
      const stat=fs.lstatSync(file)
      if(!stat.isFile()||!stat.size)return false
      if(key==='office')return stat.size===376360960
      const digest=packs[key].files.find(f=>f[0]===name)[1]
      return stat.size<=8000000&&createHash('sha256').update(fs.readFileSync(file)).digest('hex')===digest
    }catch{return false}
  }
  edition(){return this.shipped('office')&&this.shipped('ocr')?'完整离线版':'轻量版'}
  state(key){
    try{
      const item=JSON.parse(fs.readFileSync(path.join(this.root,key+'.json'),'utf8'))
      if(item.version===packs[key].version&&/^[a-z]+-[a-f0-9-]{36}$/.test(item.dir))return item
    }catch{}
    return {}
  }
  where(key){
    const item=this.state(key)
    if(key==='ocr'&&!item.dir&&this.shipped(key))return this.media
    if(!item.dir)return ''
    const folder=path.join(this.root,item.dir)
    const target=key==='office'?path.join(folder,'program','soffice.exe'):folder
    if(key==='ocr'&&!packs.ocr.files.every(([name])=>this.intact(key,folder,name)))return ''
    return fs.existsSync(target)?target:''
  }
  list(){
    return Object.entries(packs).map(([id,p])=>({id,title:p.title,version:p.version,
      shipped:this.shipped(id),ready:!!this.where(id),rollback:!!this.state(id).previous}))
  }
  activate(key,next){
    const file=path.join(this.root,key+'.json')
    const tmp=file+'.'+randomUUID()
    fs.writeFileSync(tmp,JSON.stringify(next),{flag:'wx'})
    fs.renameSync(tmp,file)
  }
  rollback(key){
    if(!Object.hasOwn(packs,key))throw Error('组件不可用')
    const {previous,dir,version}=this.state(key)
    if(!previous||!new RegExp('^'+key+'-[a-f0-9-]{36}$').test(previous)||!fs.existsSync(path.join(this.root,previous)))throw Error('没有可用的上一份组件。')
    this.activate(key,{dir:previous,previous:dir,version})
  }
  async install(key,source,fetcher,notify=()=>{}){
    if(!Object.hasOwn(packs,key))throw Error('未知组件')
    const p=packs[key], dir=key+'-'+randomUUID()
    const dest=path.join(this.root,dir)
    fs.mkdirSync(dest,{recursive:true})
    // Windows Installer rejects deep administrative images; stage in a short private
    // folder and publish the complete tree only after checking its entry point.
    const work=key==='office'?fs.mkdtempSync(path.join(os.tmpdir(),'of-')):dest
    try{
    const previous=this.state(key).dir
    for(const [i,[name,hash,url]] of p.files.entries()){
      const staged=path.join(work,name)
      notify('校验 '+p.title,i+1,p.files.length)
      if(source){
        await fs.promises.copyFile(path.join(source,name),staged,fs.constants.COPYFILE_EXCL)
      }else{
        const response=await fetcher(url,{redirect:'follow',credentials:'omit',signal:AbortSignal.timeout(1200000)})
        if(!response.ok||!response.url.startsWith('https:'))throw Error('下载失败，请改用离线导入。')
        let size=0
        await pipeline(Readable.fromWeb(response.body),async function* (stream){
          for await(const chunk of stream){
            size+=chunk.length
            if(size>(key==='office'?380000000:8000000))throw Error('组件大小超限')
            yield chunk
          }
        },fs.createWriteStream(staged,{flags:'wx'}))
      }
      await verify(staged,hash)
      if(key==='office'){
        notify('正在展开内置文档引擎',1,1)
        const image=path.join(work,'i')
        fs.mkdirSync(image)
        await extract(staged,image)
        if(!fs.existsSync(path.join(image,'program','soffice.exe')))throw Error('组件缺少转换入口')
        fs.unlinkSync(staged)
        notify('正在启用转换组件',1,1)
        for(const file of fs.readdirSync(image)){
          const from=path.join(image,file),to=path.join(dest,file)
          try{fs.renameSync(from,to)}catch(e){
            if(e.code!=='EXDEV')throw e
            await fs.promises.cp(from,to,{recursive:true,force:false,errorOnExist:true})
          }
        }
      }
    }
    this.activate(key,{version:p.version,dir,previous})
    }catch(error){
      if(path.dirname(dest)===this.root&&dir===path.basename(dest)&&/^(office|ocr)-[a-f0-9-]{36}$/.test(dir))
        await fs.promises.rm(dest,{recursive:true,force:true,maxRetries:3}).catch(()=>{})
      throw error
    }finally{
      if(work!==dest&&path.dirname(work)===os.tmpdir()&&/^of-[A-Za-z0-9]{6}$/.test(path.basename(work)))
        await fs.promises.rm(work,{recursive:true,force:true,maxRetries:3}).catch(()=>{})
    }
  }
  async prepare(data,notify){
    const action=data.action,engine=data.options?.engine
    const office=['officePdf','officeUpgrade','pptLong','pptImages'].includes(action)&&engine!=='word'||action==='notice'&&engine==='libreoffice'
    if(office&&!this.where('office')&&this.shipped('office'))await this.install('office',this.media,null,notify)
    return {OFFICEFLOW_NODE:process.execPath,OFFICEFLOW_SOFFICE:this.where('office'),OFFICEFLOW_OCR:this.where('ocr')}
  }
}
module.exports={Components,packs,verify}
