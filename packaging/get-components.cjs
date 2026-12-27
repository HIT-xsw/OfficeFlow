'use strict'
// Fetch only the assets pinned by the application, never a remote executable manifest.
const {packs,verify}=require('../desktop/components.cjs')
const fs=require('node:fs'),path=require('node:path'),{Readable}=require('node:stream')
const {pipeline}=require('node:stream/promises')
const root=path.resolve(process.env.OFFICEFLOW_PACKS||path.join(__dirname,'../components/packs'))
async function main(){
  fs.mkdirSync(root,{recursive:true})
  for(const {files} of Object.values(packs))for(const [name,expected,url] of files){
    const target=path.join(root,name)
    if(!fs.existsSync(target)){
      const response=await fetch(url,{signal:AbortSignal.timeout(1800000)})
      if(!response.ok||!response.url.startsWith('https:'))throw Error('Download failed: '+name)
      const part=target+'.'+Date.now()+'.part'
      await pipeline(Readable.fromWeb(response.body),fs.createWriteStream(part,{flags:'wx'}))
      await verify(part,expected)
      fs.copyFileSync(part,target,fs.constants.COPYFILE_EXCL)
      fs.unlinkSync(part)
    }
    await verify(target,expected)
    console.log('Verified',name)
  }
}
main().catch(e=>{console.error(e);process.exitCode=1})
