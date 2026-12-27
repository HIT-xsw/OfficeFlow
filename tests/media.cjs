'use strict'
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict'),{spawnSync}=require('node:child_process')
const engine=path.resolve(process.argv[2]||'bin/engine/OfficeFlow.Engine.exe')
fs.mkdirSync('artifacts',{recursive:true})
const root=fs.mkdtempSync(path.resolve('artifacts','媒体预览-'))
const logo=path.resolve('public/logo.png')
let attempt=0
function run(action,files,options,extras={},op='run'){
 const output=path.join(root,''+(++attempt))
 const proc=spawnSync(engine,[root],{input:JSON.stringify({op,action,files,options,output,...extras})+'\n',encoding:'utf8',maxBuffer:24000000,windowsHide:true,timeout:60000})
 assert.equal(proc.status,0,proc.stderr)
 const r=JSON.parse(proc.stdout)
 assert(r.ok,r.error)
 if(op==='run')assert(r.result.added,JSON.stringify(r.result.items))
 return r.result
}
const options={width:'295',height:'413',quality:'94',photoBackground:'#438edb',brush:[{x:.32,y:.20,r:.04,erase:1}],tolerance:42,printSheet:true,maxKB:'100',minKB:'20'}
const photo=run('photo',[logo],options)
assert.equal(photo.items.length,2)
const pic=photo.items.find(i=>i.key==='1')
assert.match(pic.reason,/295 x 413/)
assert(photo.items.some(i=>i.file.endsWith('.print.jpg')))
const preview=run('photo',[logo],options,{},'artPreview')
assert.equal(preview.pages[0].image,'data:image/jpeg;base64,'+fs.readFileSync(path.join(photo.output,pic.file)).toString('base64'))
const mark=run('imageWatermark',[logo],{text:'示例',watermarkOpacity:'18'},{logo})
assert.equal(mark.added,1)
const pdf=run('imagesPdf',[logo],{})
const material=path.join(pdf.output,pdf.items[0].file)
const roster=path.join(root,'收件人.csv')
fs.writeFileSync(roster,'\ufeff编号,姓名,用途\r\n001,王晨,存档\r\n002,王晨,缴费\r\n003,,缴费\r\n004,陈,其他\r\n004,魏,其他')
for(const input of [logo,material]){
 const recipients=run('recipientMark',[input],{purpose:'仅供验证'},{auxFiles:[roster],logo})
 assert.equal(recipients.added,2)
 assert.equal(recipients.items.filter(i=>i.state==='review').length,3)
 assert.equal(recipients.items.filter(i=>i.file!==''&&i.file.includes('王晨')).length,2)
 const proof=run('recipientMark',[input],{purpose:'仅供验证'},{auxFiles:[roster],logo},'artPreview')
 assert(proof.pages[0].image.startsWith('data:image/'))
}
console.log('PASS sheet print, cutout, preview parity, photo/PDF recipient ID matching, duplicate and missing entries')
