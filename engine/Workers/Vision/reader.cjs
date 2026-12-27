'use strict'
const fs=require('node:fs'), path=require('node:path'), crypto=require('node:crypto')
const {spawn}=require('node:child_process')
const {createInterface}=require('node:readline')
const folder=process.env.OFFICEFLOW_OCR
function checked(name,hash){
  const file=path.join(folder,name), data=fs.readFileSync(file)
  if(crypto.createHash('sha256').update(data).digest('hex')!==hash)throw Error('Invalid OCR file '+name)
  return data
}
async function main(){
  const wasm='tesseract-core-lstm.wasm.js'
  checked(wasm,'775a35df6f2ae100e02609443e6bd5cafcd07983dd6175454ca4a432a7730687')
  const lib=await require(path.join(folder,wasm))({printErr:()=>{}})
  const api=new lib.TessBaseAPI()
  lib.FS.mkdir('/data')
  for(const [lang,digest] of Object.entries({
    chi_sim:'b8a23f10c7de500891eb458a8adc9cc58ab7f242f08b7d149f5e9aea4ad5db7c',
    eng:'45b4cb346724ac1774f1c36f42f182b887bcdb28ebe63e6fff90ac41f3fcff91'
  })){
    const model=checked(lang+'.traineddata.gz',digest)
    lib.FS.writeFile('/data/'+lang+'.traineddata',require('node:zlib').gunzipSync(model))
  }
  if(api.Init('/data','eng+chi_sim',1)!==0)throw Error('Missing trained data')
  api.SetPageSegMode(6)
  const args=['-NoProfile','-NonInteractive','-File',path.join(__dirname,'WinVision.ps1'),
     '-Task','png','-InputFile',process.env.OFFICEFLOW_SCAN]
  if(process.env.OFFICEFLOW_PAGES)args.push('-Pages',process.env.OFFICEFLOW_PAGES)
  const child=spawn(path.join(process.env.SystemRoot,'System32/WindowsPowerShell/v1.0/powershell.exe'),args,{stdio:['ignore','pipe','inherit'],windowsHide:true})
  const done=new Promise((res,rej)=>{child.on('error',rej);child.on('close',res)})
  for await(const line of createInterface({input:child.stdout,crlfDelay:Infinity})){
    const split=line.indexOf(':')
    const Number=parseInt(line.slice(0,split),10), bytes=Buffer.from(line.slice(split+1),'base64')
    if(!Number||!bytes.length||bytes.length>60*1024*1024)throw Error('Invalid image')
    lib.FS.writeFile('/input',bytes)
    if(api.SetImageFile(1,0,0)!==0)throw Error('Cannot decode input image')
    let Width=0, Height=0, n=0
    const Words=[]
    for(const row of api.GetTSVText(0).split('\n')){
      const a=row.split('\t')
      if(a[0]==='1'){Width=+a[8];Height=+a[9]}
      if(a[0]==='4')n++
      if(a[0]==='5'&&a[11]?.trim())Words.push({Text:a[11],X:+a[6],Y:+a[7],W:+a[8],H:+a[9],Line:n})
    }
    console.log(JSON.stringify({Number,Width,Height,Words,Numbers:[],Language:'Tesseract eng+chi_sim'}))
    api.Clear()
    lib.FS.unlink('/input')
  }
  api.End()
  if(await done)throw Error('Page rendering failed')
}
main().catch(e=>{console.error(e.message);process.exitCode=1})
