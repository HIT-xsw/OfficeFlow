const assert = require('node:assert/strict')
const {spawnSync}=require('node:child_process')
const fs=require('node:fs'),p=require('node:path'),os=require('node:os')
const binary=process.argv[2]||p.resolve(__dirname,'../bin/engine/OfficeFlow.Engine.exe')
const data=fs.mkdtempSync(p.resolve(process.env.OFFICEFLOW_TEST_DIR||os.tmpdir(),'OF 测试 '))
let checks=0
function req(a,crash=false){
 const child=spawnSync(binary,[data],{windowsHide:true,input:JSON.stringify(a)+'\n',encoding:'utf8',env:{...process.env,OFFICEFLOW_TEST_MODE:'1',OFFICEFLOW_TEST_CRASH:crash?'after-move':''},timeout:180000,maxBuffer:10000000})
 if(crash){assert.equal(child.status,77,child.stdout);return}
 assert.equal(child.status,0,child.stderr||child.error?.message)
 const r=JSON.parse(child.stdout);assert(r.ok,r.error);checks++
 return r.result
}
function text(dir,name,s){const f=p.join(dir,name);fs.writeFileSync(f,'\uFEFF'+s);return f}
function run(action,files,options={}){return req({op:'run',action,files,options,output:p.join(data,action)})}
function file(job,i=0){assert(job.items[i]?.file,JSON.stringify(job.items[i]));return p.join(job.output,job.items[i].file)}
console.log('fixtures',data)
let x=req({op:'example',action:'notice'}),call={op:'run',action:'notice',...x,options:{engine:'builtin'}}
let one=req(call)
assert.equal(one.added,2);assert.equal(one.status,'review')
const f=file(one),t=fs.statSync(f).mtimeMs;assert(fs.readFileSync(f).subarray(0,5).equals(Buffer.from('%PDF-')))
const three=req({...call,options:{...call.options,rowEdits:{}}})
assert.equal(three.added,0);assert.equal(three.reused,2)
fs.appendFileSync(x.files[0],'东楼 301')
const done=req(call)
assert.equal(done.added,1);assert.equal(done.reused,2);assert.equal(fs.statSync(f).mtimeMs,t)
const filter=req({...call,output:p.join(data,'filter'),options:{row_filter:{field:'单位',operator:'eq',value:'教务处'},outputFormat:'both'}})
assert.equal(filter.added,2);assert.equal(filter.items.filter(i=>i.state==='skipped').length,2)
console.log('PASS notice + retry + case filter + docx')
const interrupted={...call,output:p.join(data,'crash')}
req(interrupted,true)
const history=req({op:'history'})
assert.equal(history[0].status,'interrupted');assert.equal(history[0].added,1)
assert.equal(history[0].canUndo,true)
assert.equal(history[0].items.filter(i=>i.state==='done').length,1)
assert.equal(history[0].items.filter(i=>i.file).length,1)
const after=req(interrupted)
assert.equal(after.added,2);assert.equal(after.reused,1)
assert.equal(fs.readdirSync(after.output).filter(x=>x.endsWith('.pdf')).length,3)
const preview=req({op:'previewUndo',id:one.id})
assert.equal(preview.kept.length,2)
assert.equal(preview.files.length,0)
assert.equal(req({op:'undo',id:one.id}).kept.length,2)
assert(fs.existsSync(file(one)))
const clean=req({...call,output:p.join(data,'undo')})
const edited=file(clean);fs.appendFileSync(edited,' manual')
const list=req({op:'previewUndo',id:clean.id})
assert.equal(list.kept.length,1);assert.equal(list.files.length,2)
assert(fs.existsSync(file(clean,1)))
const undo=req({op:'undo',id:clean.id})
assert.equal(undo.kept.length,1)
assert.equal(fs.existsSync(edited),true)
assert(!fs.existsSync(file(clean,1)))
assert.equal(fs.readFileSync(edited).subarray(-7).toString(),' manual')
console.log('PASS interrupt + restart + non-destructive undo')
const missing=text(data,'缺编号.csv','编号,姓名,单位,报到地点\r\n001,林,后勤,东\r\n,王,教务,\r\n,何,财务,南')
const amend={...call,files:[missing],output:p.join(data,'补填')}
const before=req(amend)
assert.equal(before.added,1)
assert.equal(before.items.filter(i=>i.missing).length,2)
const key=before.items[1].rowId
const update={'编号':'001','报到地点':'北'}
const editedTask={...amend,options:{rowEdits:{[key]:update}}}
const collision=req(editedTask)
assert.equal(collision.added,0);assert.equal(collision.items[1].missing[0],'编号')
update['编号']='002'
const ok=req(editedTask)
assert.equal(ok.added,1);assert.equal(ok.items[1].key,'002')
const copied=p.join(data,'另一份名单.csv')
fs.copyFileSync(missing,copied)
assert.equal(req({...editedTask,files:[copied]}).items[1].missing.length,2)
console.log('PASS row correction and cross-roster isolation')
const pdfs=fs.readdirSync(interrupted.output).filter(f=>f.endsWith('.pdf')).map(f=>p.join(interrupted.output,f))
const merged=run('pdfMerge',pdfs)
assert.equal(merged.added,1)
assert.equal(run('pdfSplit',[file(merged)]).added,3)
assert.equal(run('pdfPages',[file(merged)],{pages:'3,1,2-3'}).added,1)
const slides=run('pdfPpt',[file(merged)])
assert.equal(slides.added,1,JSON.stringify(slides))
assert.equal(run('pptAssets',[file(slides)]).added,1)
assert.equal(run('pdfWatermark',[file(merged)],{text:'内部样本'}).added,1)
const doc=run('replace',[x.template],{search:'报到通知书',replacement:'开课函'})
assert.equal(doc.added,1,JSON.stringify(doc))
console.log('PASS PDF and Word tools')
for(const tool of ['resize','photo','imageWatermark']){
 let q=run(tool,[p.resolve(__dirname,'../public/logo.png')],{width:'295',height:'413',quality:'88',text:'仅示例'})
 assert.equal(q.added,1,JSON.stringify(q))
 const data=fs.readFileSync(file(q))
 assert.equal(data[0],255)
}
const invoice=text(data,'票据.xml','<Invoice><InvoiceNumber>12345678901234567890</InvoiceNumber><InvoiceDate>2026-09-20</InvoiceDate><TotalAmountWithTax>320.00</TotalAmountWithTax></Invoice>')
const dup=p.join(data,'副本.xml');fs.copyFileSync(invoice,dup)
const ledger=run('invoice',[invoice,dup]);assert.equal(ledger.items.filter(i=>i.source).length,2);assert.equal(ledger.items.filter(i=>i.state==='skipped').length,1)
const check=req({op:'table',path:p.join(ledger.output,'发票台账.xlsx')})
assert.equal(check.rows[1][0],'12345678901234567890');assert.equal(+check.rows[1][2],320)
console.log('PASS image transforms and invoice candidate deduplication')
if(process.argv.includes('--large')){
 const rows=['编号,姓名,单位,报到地点',...Array.from({length:120},(_,i)=>String(i+1).padStart(4,'0')+',职员'+i+','+(i===118?'多页测试'.repeat(1200):'部门')+','+(i===119?'':'报告厅'))]
 const input=text(data,'120人.csv',rows.join('\r\n'))
 const task={...call,files:[input],output:p.join(data,'120')}
 const a=req(task);assert.equal(a.items.filter(i=>i.state==='done').length,118);assert.equal(a.items.filter(i=>i.state==='review').length,2)
 rows[120]+='分会场';text(data,'120人.csv',rows.join('\r\n'))
 const b=req(task);assert.equal(b.items.filter(i=>i.state==='done').length,119);assert.equal(b.reused,118)
 rows[119]='0119,职员118,研发部,报告厅';text(data,'120人.csv',rows.join('\r\n'))
 const c=req(task);assert.equal(c.reused,119);assert.equal(c.added,1);assert.equal(c.status,'done')
 console.log('PASS 120 rows: 118,119,120')
}
console.log('PASS',checks,'engine requests')
