'use strict'
// Capture only a new blank application profile. Do not commit screenshots from real batches.
const fs=require('node:fs'),path=require('node:path'),{_electron}=require('playwright')
const root=path.resolve(__dirname,'..')
const d=path.join(root,'artifacts')
fs.mkdirSync(d,{recursive:true})
const sandbox=fs.mkdtempSync(path.join(d,'shots-'))
const env={...process.env,OFFICEFLOW_SANDBOX:sandbox}
delete env.ELECTRON_RUN_AS_NODE
async function capture(){
 const app=await _electron.launch({executablePath:require('electron'),env,args:[root,'--test-session','--disable-gpu','--disable-background-networking'],timeout:55000})
 try {
   const page=await app.firstWindow()
   const snap=async name=>{
     await page.waitForTimeout(950)
     const data=await app.evaluate(async({BrowserWindow})=>{
       const page=BrowserWindow.getAllWindows()[0].webContents
       const frame=()=>page.capturePage(undefined,{stayHidden:true,stayAwake:true})
       await frame()
       await new Promise(r=>setTimeout(r,460))
       return (await frame()).resize({width:1200}).toPNG().toString('base64')
     })
     fs.writeFileSync(path.join(sandbox,name+'.png'),Buffer.from(data,'base64'))
   }
   console.log(sandbox)
   await page.waitForSelector('.scene')
   await snap('home')
   await page.getByRole('button',{name:'编排工作流'}).click()
   await page.waitForSelector('.react-flow__node')
   await snap('workflow')
   await page.getByRole('button',{name:'模板库',exact:true}).click()
   await snap('templates')
 } finally {await app.close()}
}
capture().catch(e=>{console.error(e);process.exitCode=1})
