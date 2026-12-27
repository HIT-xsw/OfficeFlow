'use strict'
// Windows x64. No ambient documents, Microsoft Office, live download or UI.
// Standalone and desktop/runner.execute each get a fresh output directory.
const fs=require('node:fs')
const os=require('node:os')
const p=require('node:path')
const {pathToFileURL}=require('node:url')
const {spawnSync}=require('node:child_process')
const {createHash}=require('node:crypto')
const assert=require('node:assert/strict')
const {unzipSync,zipSync,strToU8,strFromU8}=require('fflate')
const runner=require('../desktop/runner.cjs')
const root=p.resolve(__dirname,'..')
const preferred=['rc2','rc','engine'].find(dir=>fs.existsSync(p.join(root,'bin',dir,'OfficeFlow.Engine.exe')))
const engine=p.resolve(process.argv[2]||p.join(process.env.OFFICEFLOW_ENGINE_DIR||p.join(root,'bin',preferred||'engine'),'OfficeFlow.Engine.exe'))
const requested=new Set(process.argv.slice(3))
const lo=process.env.OFFICEFLOW_SOFFICE
const usesOffice=new Set(['officePdf','officeUpgrade','pptImages','pptLong'])
const fileType=name=>p.extname(name).slice(1).toLowerCase()
const hash=file=>createHash('sha256').update(fs.readFileSync(file)).digest('hex')
const failMessage=e=>String(e.message||e).replace(/\s+/g,' ').slice(0,240)

// A valid one-page document with a large, intentionally unfiltered stream.
// A typical already-encoded PDF can legitimately produce no smaller copy.
function plainPdf() {
  const stream='BT /F1 18 Tf 60 680 Td (OfficeFlow sample 12345) Tj ET\n'+
    Array.from({length:800},(_,i)=>'0.8 w 100 '+(20+i%400)+' m 300 '+(20+i%400)+' l S\n').join('')
  const parts=[
    '<< /Type /Catalog /Pages 2 0 R >>',
    '<< /Type /Pages /Kids [3 0 R] /Count 1 >>',
    '<< /Type /Page /Parent 2 0 R /MediaBox [0 0 540 720] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>',
    '<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>',
    '<< /Length '+stream.length+' >>\nstream\n'+stream+'endstream',
  ]
  let body='%PDF-1.4\n'
  const offsets=parts.map((value,i)=>{
    const offset=body.length
    body+=(i+1)+' 0 obj\n'+value+'\nendobj\n'
    return String(offset).padStart(10,'0')+' 00000 n \n'
  })
  return Buffer.from(body+'xref\n0 6\n0000000000 65535 f \n'+offsets.join('')+
    'trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n'+body.length+'\n%%EOF\n','ascii')
}

async function exercise(temp) {
  const source=p.join(temp,'虚构资料')
  const data=p.join(temp,'batch')
  const profile=p.join(temp,'profiles')
  for(const dir of [source,data,profile]) fs.mkdirSync(dir)
  const env={...process.env,TEMP:profile,TMP:profile,APPDATA:profile,LOCALAPPDATA:profile,
    OFFICEFLOW_TEST_MODE:'0',OFFICEFLOW_CONTROL:'',OFFICEFLOW_TEST_CRASH:''}
  const run=(exe,args,opts={})=>{
    const r=spawnSync(exe,args,{windowsHide:true,encoding:'utf8',timeout:210000,maxBuffer:16000000,env,...opts})
    assert.equal(r.status,0,(r.error?.message||r.stderr||'')+' '+(r.stdout||'').slice(0,160))
    return r.stdout
  }
  const invoke=request=>{
    assert.notEqual(request.options?.engine,'word','本组测试不允许启动 Microsoft Office')
    const reply=JSON.parse(run(engine,[data],{input:JSON.stringify(request)+'\n'}))
    assert(reply.ok,reply.error)
    return reply.result
  }
  const write=(name,bytes)=>{
    const file=p.join(source,name)
    fs.writeFileSync(file,typeof bytes==='string'?'\uFEFF'+bytes:bytes,{flag:'wx'})
    return file
  }
  const example=action=>{
    const {files,template,folder}=invoke({op:'example',action})
    return {files,template,folder}
  }
  const notice=example('notice'),archive=example('archive'),monthly=example('monthly')
  const logo=write('图标.png',fs.readFileSync(p.join(root,'public/logo.png')))
  const plain=write('可压缩示例.pdf',plainPdf())
  const a=write('甲组_签到.csv','编号,姓名,单位,报到地点\r\n001,林知夏,甲组,西楼\r\n002,陈鸣,乙组,东楼\r\n')
  const b=write('乙组_签到.csv','编号,姓名,单位,报到地点\r\n001,林知夏,甲组,南楼\r\n003,方圆,丙组,北楼\r\n')
  const same=write('甲组_留底.csv',fs.readFileSync(a))
  const invoice=write('虚构票据.xml','<Invoice><InvoiceNumber>12345678901234567890</InvoiceNumber><InvoiceDate>2026-09-20</InvoiceDate><TotalAmountWithTax>320.00</TotalAmountWithTax></Invoice>')
  const setup=(action,files,extra={})=>{
    const result=invoke({op:'run',action,files,options:{engine:'builtin'},...extra,output:p.join(temp,'fixture-'+action)})
    const products=result.items.filter(i=>i.file&&i.state==='done').map(i=>p.join(result.output,i.file))
    assert(products.length,'前置样本生成失败 '+action+' '+JSON.stringify(result.items).slice(0,240))
    return products
  }
  const pdfs=setup('notice',[a],{template:notice.template}).filter(f=>fileType(f)==='pdf')
  assert.equal(pdfs.length,2)
  const [pdf]=setup('pdfMerge',pdfs)
  const [rawPpt]=setup('pdfPpt',[pdf])
  const slide=unzipSync(fs.readFileSync(rawPpt))
  const part='ppt/slides/slide1.xml'
  const caption='<p:sp><p:nvSpPr><p:cNvPr id="88" name="合成标题"/><p:cNvSpPr/><p:nvPr/></p:nvSpPr>'+
    '<p:spPr><a:xfrm><a:off x="50000" y="50000"/><a:ext cx="2000000" cy="400000"/></a:xfrm></p:spPr>'+
    '<p:txBody><a:bodyPr/><a:lstStyle/><a:p><a:r><a:rPr lang="zh-CN"><a:ea typeface="宋体"/></a:rPr>'+
    '<a:t>演示标题</a:t></a:r></a:p></p:txBody></p:sp>'
  const xml=strFromU8(slide[part]).replace('</p:spTree>',caption+'</p:spTree>')
  assert(xml.includes('演示标题'))
  slide[part]=strToU8(xml)
  const ppt=write('示范课件.pptx',zipSync(slide,{level:3}))
  const extraPpt=write('第二讲.pptx',fs.readFileSync(ppt))
  let legacy,legacyError
  if(lo&&(!requested.size||requested.has('officeUpgrade'))) {
    try {
      const profileURL=pathToFileURL(p.join(profile,'legacy')).href
      run(lo,['-env:UserInstallation='+profileURL,'--headless','--norestore','--nofirststartwizard',
        '--convert-to','doc:MS Word 97','--outdir',source,notice.template])
      legacy=p.join(source,p.parse(notice.template).name+'.doc')
      assert.equal(fs.readFileSync(legacy).subarray(0,8).toString('hex'),'d0cf11e0a1b11ae1')
    } catch(e) { legacyError=e }
  }
  const job=(files,options={},extras={})=>({files,options:{engine:'builtin',...options},...extras})
  const cases={
    notice:job(notice.files,{},notice),archive:job(archive.files,{},archive),monthly:job(monthly.files),
    merge:job([a,b]),compare:job([a,b],{idColumn:'编号'}),sheetSplit:job([a],{rowsPerFile:'1'}),
    sheetCheck:job([a],{idColumn:'编号',requiredColumns:'姓名,单位'}),sheetClean:job([a]),invoice:job([invoice]),
    pdfMerge:job(pdfs),pdfSplit:job([pdf]),pdfPages:job([pdf],{pages:'2,1'}),pdfRotate:job([pdf],{rotation:'90',pages:'2'}),
    pdfCompress:job([plain,pdf]),pdfWatermark:job([pdf],{text:'虚构演示',watermarkOpacity:22}),
    pdfImages:job([pdf]),pdfWord:job([pdf]),pdfExcel:job([pdf]),pdfPpt:job([pdf]),ocr:job([pdf]),
    replace:job([notice.template],{search:'报到通知书',replacement:'课程通知'}),
    wordStyle:job([notice.template],{style:'Normal',font:'微软雅黑',fontSize:'12'}),wordCheck:job([notice.template]),
    officePdf:job([notice.template]),officeUpgrade:job([legacy]),
    pptAssets:job([ppt]),pptText:job([ppt]),pptMerge:job([ppt,extraPpt]),pptSplit:job([ppt]),pptFont:job([ppt],{font:'微软雅黑'}),
    pptImages:job([ppt]),pptLong:job([ppt]),
    imagesPdf:job([logo]),photo:job([logo],{width:'295',height:'413',quality:'92'}),
    resize:job([logo],{width:'160',height:'160',format:'png'}),imageWatermark:job([logo],{text:'虚构样张'}),
    recipientMark:job([logo],{purpose:'测试'}, {auxFiles:[a]}),
    rename:job([a,b],{prefix:'演示'}),classify:job([a,logo]),duplicates:job([a,same]),zip:job([a,b]),
    groupZip:job([a,same,b],{groupBy:'prefix'}),
  }
  assert.deepEqual(Object.keys(cases).sort(),Object.keys(runner.tools).sort(),'工具目录和测试用例不同步')
  const paths=new Set()
  for(const task of Object.values(cases)) {
    for(const file of [...task.files,task.template,...task.auxFiles||[]]) if(file) paths.add(file)
    if(task.folder) for(const file of fs.readdirSync(task.folder)) paths.add(p.join(task.folder,file))
  }
  const before=Array.from(paths,hash)
  const logs=[]
  for(const [action,config] of Object.entries(cases)) {
    if(requested.size&&!requested.has(action)) continue
    if(!lo&&usesOffice.has(action)) {
      console.log('SKIP',action,'需配置 OFFICEFLOW_SOFFICE')
      logs.push('skip')
      continue
    }
    const signatures=[]
    for(const mode of ['direct','runner']) {
      if(usesOffice.has(action)) console.log('RUN',action,mode,'· LibreOffice')
      const output=p.join(temp,mode,action)
      const request={op:'run',action,output,...config}
      try {
        if(action==='officeUpgrade'&&legacyError) throw legacyError
        const result=mode==='direct'?invoke(request):await runner.execute(request,async task=>invoke(task),()=>{},()=>false)
        signatures.push(check(action,config,output,result))
      } catch(error) {
        signatures.push(null)
        console.error('FAIL',action,mode,failMessage(error))
      }
    }
    try {
      assert(signatures.every(Boolean))
      assert.deepEqual(signatures[0],signatures[1])
      logs.push('pass')
      const s=signatures[0]
      console.log('PASS',action,'×2',s.status,s.files.length,'files',s.review,'review',s.skipped,'skipped')
    } catch(e) {
      if(signatures.every(Boolean)) console.error('MISMATCH',action,failMessage(e))
      logs.push('fail')
    }
  }
  assert.deepEqual(Array.from(paths,hash),before,'源文件不得被更改')
  const count=key=>logs.filter(x=>x===key).length
  console.log('SUMMARY',count('pass'),'passed',count('skip'),'skipped',count('fail'),'failed | inputs preserved')
  if(count('fail')) process.exitCode=1
}

function check(action,config,output,result) {
  assert(['done','review'].includes(result.status)&&result.items.length,'无有效返回 '+JSON.stringify(result).slice(0,200))
  assert.equal(result.output,output)
  const items=result.items
  const review=items.filter(i=>i.state==='review')
  const files=Array.from(new Set(items.filter(i=>i.file).map(i=>i.file))).sort()
  const info=JSON.stringify(items).slice(0,250)
  const expected={notice:1,archive:2,monthly:2}
  if(action in expected) assert.equal(review.length,expected[action],info)
  else if(action==='wordCheck') assert(review.length&&review.some(i=>/姓名|单位|报到地点/.test(i.reason)),info)
  else if(!['pdfExcel','pdfWord','ocr'].includes(action)) assert.equal(review.length,0,info)
  if(action==='wordCheck') assert.equal(files.length,0)
  else assert(files.length&&result.added>0,info)
  if(action==='pdfCompress') {
    const compressed=items.find(i=>i.label===p.basename(config.files[0]))
    assert(compressed?.file,info)
    assert(fs.statSync(p.join(output,compressed.file)).size<fs.statSync(config.files[0]).size,info)
  }
  const count={pdfSplit:2,pdfImages:2,pptImages:2,pptSplit:2,groupZip:2,sheetSplit:2,recipientMark:2,notice:2}
  if (action in count) assert.equal(files.length,count[action],info)
  const t=runner.tools[action]
  const allowed=config.options.format==='png'?t.variants:t.output
  for(const name of files) {
    assert(!p.isAbsolute(name)&&!p.relative(output,p.resolve(output,name)).startsWith('..'))
    const data=fs.readFileSync(p.join(output,name))
    assert(data.length>0)
    const ext=fileType(name)
    assert(allowed.includes('*')||allowed.includes(ext),'非预期输出类型 '+ext)
    if(ext==='pdf') assert.equal(data.subarray(0,5).toString(),'%PDF-')
    if(ext==='jpg') assert.equal(data.readUInt16BE(),0xffd8)
    if(ext==='png') assert.equal(data.subarray(0,8).toString('hex'),'89504e470d0a1a0a')
    if(action==='pptText') assert(data.includes('演示标题'))
    if(['zip','docx','xlsx','pptx'].includes(ext)) {
      const entries=unzipSync(data)
      assert(Object.keys(entries).length)
      const main={docx:'word/document.xml',xlsx:'xl/workbook.xml',pptx:'ppt/presentation.xml'}[ext]
      if(main) assert(entries[main]?.length,'缺少 '+main)
      if(action==='replace') assert(strFromU8(entries[main]).includes('课程通知'))
      if(action==='pptFont') assert(strFromU8(entries['ppt/slides/slide1.xml']).includes('微软雅黑'))
      if(action==='pptMerge') assert.equal(Object.keys(entries).filter(s=>/^ppt\/slides\/slide\d+\.xml$/.test(s)).length,4)
      if(action==='invoice') assert(Object.values(entries).some(part=>strFromU8(part).includes('12345678901234567890')))
    }
  }
  return {files,status:result.status,review:review.length,skipped:items.filter(i=>i.state==='skipped').length}
}

async function main() {
  assert(fs.existsSync(engine),'找不到本地引擎')
  const dll=p.join(p.dirname(engine),'OfficeFlow.Engine.dll')
  if(fs.existsSync(dll)) console.log('Engine DLL SHA-256',hash(dll))
  console.log('Runner SHA-256',hash(require.resolve('../desktop/runner.cjs')))
  if(lo) assert(p.isAbsolute(lo)&&fs.existsSync(lo),'OFFICEFLOW_SOFFICE 必须指向已安装或隔离展开的程序')
  for (const id of requested) assert(Object.hasOwn(runner.tools,id),'未知测试动作 '+id)
  const parent=fs.realpathSync(process.env.OFFICEFLOW_TEST_DIR||os.tmpdir())
  const temp=fs.mkdtempSync(p.join(parent,'ofmatrix-'))
  try {await exercise(temp)}
  finally {
    assert.equal(p.dirname(fs.realpathSync(temp)),parent)
    assert.match(p.basename(temp),/^ofmatrix-\w{6}$/)
    fs.rmSync(temp,{recursive:true,maxRetries:4,retryDelay:250})
  }
}
main().catch(e=>{console.error(failMessage(e));process.exitCode=1})
