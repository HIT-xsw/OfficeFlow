'use strict'
// No user file parameters. Only synthetic, macro-free, local OOXML fixtures are opened.
const fs = require('node:fs')
const path = require('node:path')
const {createHash} = require('node:crypto')
const {spawnSync} = require('node:child_process')
const {zipSync, strToU8} = require('fflate')
const {execute} = require('../../desktop/runner.cjs')

const root = path.resolve(__dirname, '../..')
const build = process.env.OFFICEFLOW_MATRIX_BIN || 'engine'
if(!/^(?:rc\d*|engine)$/.test(build)) throw Error('候选目录名无效。')
const exe = path.join(root, 'bin',build,'OfficeFlow.Engine.exe')
const sha = data => createHash('sha256').update(data).digest('hex')
const engine = process.argv[2]
const cases = process.argv.slice(3)
if (cases.some(x => !/^(docx|xlsx|pptx)-(standalone|workflow)$/.test(x))) throw Error('测试项名称无效。')
if (!['word','builtin'].includes(engine)) throw Error('请指定 word 或 builtin。')
if (engine === 'builtin' && !fs.existsSync(process.env.OFFICEFLOW_SOFFICE || '')) throw Error('请先指定 OFFICEFLOW_SOFFICE。')
if (process.platform !== 'win32' || !fs.existsSync(exe)) throw Error('需要 Windows 和 bin/'+build+' 下的候选引擎。')
const work = process.env.OFFICEFLOW_MATRIX_DIR || require('node:os').tmpdir()
fs.mkdirSync(work,{recursive:true})
const dir = fs.mkdtempSync(path.join(path.resolve(work),'OfficeMatrix-'))
const docs = path.join(dir,'合成 文件')
fs.mkdirSync(docs)
const version = file => {
  const ps = path.join(process.env.SystemRoot,'System32/WindowsPowerShell/v1.0/powershell.exe')
  const p = spawnSync(ps,['-NoProfile','-NonInteractive','-Command','[System.Diagnostics.FileVersionInfo]::GetVersionInfo($env:OF_VERSION_FILE).FileVersion'],{
    windowsHide:true, encoding:'utf8', timeout:10000, env:{...process.env,OF_VERSION_FILE:file}
  })
  return p.status === 0 ? p.stdout.trim() : '未获取'
}
const R='http://schemas.openxmlformats.org/officeDocument/2006/relationships'
const NS='http://schemas.openxmlformats.org/'
const rels = pairs => '<Relationships xmlns="'+NS+'package/2006/relationships">'+
  pairs.map(([kind,to],i)=>'<Relationship Id="rId'+(i+1)+'" Type="'+R+'/'+kind+'" Target="'+to+'"/>').join('')+'</Relationships>'
function write(filename, main, types, parts) {
  const data = {
    '[Content_Types].xml':'<Types xmlns="'+NS+'package/2006/content-types">'+
      '<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/>'+
      Object.entries(types).map(([name,type])=>'<Override PartName="/'+name+'" ContentType="application/vnd.openxmlformats-officedocument.'+type+'+xml"/>').join('')+'</Types>',
    '_rels/.rels':rels([['officeDocument',main]]), ...parts
  }
  const f=path.join(docs,filename)
  fs.writeFileSync(f,zipSync(Object.fromEntries(Object.entries(data).map(([name,value])=>[name,strToU8(value)])),
    {mtime:new Date(2024,0,1),level:6}),{flag:'wx'})
  return f
}
function word() {
  const parts = ['培训通知 0007','报到地点 0008'].map((line,i)=>'<w:p><w:r><w:rPr><w:rFonts w:eastAsia="等线" w:ascii="Arial"/><w:sz w:val="30"/></w:rPr>'+
    (i?'<w:br w:type="page"/>':'')+'<w:t>'+line+'</w:t></w:r></w:p>')
  return write('培训 通知.docx','word/document.xml',{'word/document.xml':'wordprocessingml.document.main'},{
    'word/document.xml':'<w:document xmlns:w="'+NS+'wordprocessingml/2006/main"><w:body>'+parts.join('')+
      '<w:sectPr><w:pgSz w:w="11906" w:h="16838"/><w:pgMar w:top="1440" w:bottom="1440" w:left="1440" w:right="1440" w:header="720" w:footer="720" w:gutter="0"/></w:sectPr></w:body></w:document>'
  })
}
function workbook() {
  const ns=NS+'spreadsheetml/2006/main'
  const tab=(title,num)=>'<worksheet xmlns="'+ns+'"><dimension ref="A1:B1"/><cols><col min="1" max="2" width="24" customWidth="1"/></cols>'+
    '<sheetData><row r="1"><c r="A1" t="inlineStr"><is><t>'+title+'</t></is></c><c r="B1" t="inlineStr"><is><t>'+num+'</t></is></c></row></sheetData></worksheet>'
  return write('培训 项目.xlsx','xl/workbook.xml',{
    'xl/workbook.xml':'spreadsheetml.sheet.main','xl/worksheets/sheet1.xml':'spreadsheetml.worksheet','xl/worksheets/sheet2.xml':'spreadsheetml.worksheet'
  },{
    'xl/workbook.xml':'<workbook xmlns="'+ns+'" xmlns:r="'+R+'"><sheets><sheet name="一组" sheetId="1" r:id="rId1"/><sheet name="二组" sheetId="2" r:id="rId2"/></sheets></workbook>',
    'xl/_rels/workbook.xml.rels':rels([['worksheet','worksheets/sheet1.xml'],['worksheet','worksheets/sheet2.xml']]),
    'xl/worksheets/sheet1.xml':tab('培训项目','0007'),'xl/worksheets/sheet2.xml':tab('材料领取','0008')
  })
}
function presentation() {
  const attrs=' xmlns:p="'+NS+'presentationml/2006/main" xmlns:r="'+R+'" xmlns:a="'+NS+'drawingml/2006/main"'
  const tree='<p:spTree><p:nvGrpSpPr><p:cNvPr id="1" name=""/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="0" cy="0"/><a:chOff x="0" y="0"/><a:chExt cx="0" cy="0"/></a:xfrm></p:grpSpPr>'
  const colors='<p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr>'
  const slide=title=>'<p:sld'+attrs+'><p:cSld>'+tree+'<p:sp><p:nvSpPr><p:cNvPr id="2" name="标题"/><p:cNvSpPr txBox="1"/><p:nvPr/></p:nvSpPr>'+
    '<p:spPr><a:xfrm><a:off x="914400" y="1143000"/><a:ext cx="7416800" cy="1143000"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom><a:noFill/></p:spPr>'+
    '<p:txBody><a:bodyPr/><a:lstStyle/><a:p><a:r><a:rPr lang="zh-CN" sz="2800"><a:solidFill><a:srgbClr val="223344"/></a:solidFill><a:latin typeface="Arial"/><a:ea typeface="等线"/></a:rPr>'+
    '<a:t>'+title+'</a:t></a:r></a:p></p:txBody></p:sp></p:spTree></p:cSld>'+colors+'</p:sld>'
  const font='<a:latin typeface="Arial"/><a:ea typeface="等线"/><a:cs typeface="Arial"/>'
  const fill='<a:solidFill><a:schemeClr val="phClr"/></a:solidFill>'
  const theme='<a:theme xmlns:a="'+NS+'drawingml/2006/main" name="OfficeFlow"><a:themeElements><a:clrScheme name="OfficeFlow">'+
    ['dk1','lt1','dk2','lt2','accent1','accent2','accent3','accent4','accent5','accent6','hlink','folHlink'].map((k,i)=>'<a:'+k+'><a:srgbClr val="'+(i%2?'FFFFFF':'223344')+'"/></a:'+k+'>').join('')+
    '</a:clrScheme><a:fontScheme name="Demo"><a:majorFont>'+font+'</a:majorFont><a:minorFont>'+font+'</a:minorFont></a:fontScheme>'+
    '<a:fmtScheme name="Demo"><a:fillStyleLst>'+fill.repeat(3)+'</a:fillStyleLst><a:lnStyleLst>'+('<a:ln w="6350">'+fill+'</a:ln>').repeat(3)+'</a:lnStyleLst>'+
    '<a:effectStyleLst>'+'<a:effectStyle><a:effectLst/></a:effectStyle>'.repeat(3)+'</a:effectStyleLst><a:bgFillStyleLst>'+fill.repeat(3)+'</a:bgFillStyleLst></a:fmtScheme></a:themeElements></a:theme>'
  const layout=rels([['slideLayout','../slideLayouts/slideLayout1.xml']])
  return write('会议 讲义.pptx','ppt/presentation.xml',{
    'ppt/presentation.xml':'presentationml.presentation.main','ppt/slideMasters/slideMaster1.xml':'presentationml.slideMaster',
    'ppt/slideLayouts/slideLayout1.xml':'presentationml.slideLayout','ppt/slides/slide1.xml':'presentationml.slide',
    'ppt/slides/slide2.xml':'presentationml.slide','ppt/theme/theme1.xml':'theme'
  },{
    'ppt/_rels/presentation.xml.rels':rels([['slideMaster','slideMasters/slideMaster1.xml'],['slide','slides/slide1.xml'],['slide','slides/slide2.xml']]),
    'ppt/slideMasters/_rels/slideMaster1.xml.rels':rels([['slideLayout','../slideLayouts/slideLayout1.xml'],['theme','../theme/theme1.xml']]),
    'ppt/slideLayouts/_rels/slideLayout1.xml.rels':rels([['slideMaster','../slideMasters/slideMaster1.xml']]),
    'ppt/slides/_rels/slide1.xml.rels':layout,'ppt/slides/_rels/slide2.xml.rels':layout,
    'ppt/presentation.xml':'<p:presentation'+attrs+'><p:sldMasterIdLst><p:sldMasterId id="2147483648" r:id="rId1"/></p:sldMasterIdLst><p:sldIdLst>'+
      '<p:sldId id="256" r:id="rId2"/><p:sldId id="257" r:id="rId3"/></p:sldIdLst><p:sldSz cx="9144000" cy="6858000" type="screen4x3"/><p:notesSz cx="6858000" cy="9144000"/></p:presentation>',
    'ppt/slideMasters/slideMaster1.xml':'<p:sldMaster'+attrs+'><p:cSld>'+tree+'</p:spTree></p:cSld><p:clrMap bg1="lt1" tx1="dk1" bg2="lt2" tx2="dk2" accent1="accent1" accent2="accent2" accent3="accent3" accent4="accent4" accent5="accent5" accent6="accent6" hlink="hlink" folHlink="folHlink"/>'+
      '<p:sldLayoutIdLst><p:sldLayoutId id="2147483649" r:id="rId1"/></p:sldLayoutIdLst></p:sldMaster>',
    'ppt/slideLayouts/slideLayout1.xml':'<p:sldLayout'+attrs+' type="blank" preserve="1"><p:cSld name="Blank">'+tree+'</p:spTree></p:cSld>'+colors+'</p:sldLayout>',
    'ppt/theme/theme1.xml':theme,'ppt/slides/slide1.xml':slide('会议通知 0007'),'ppt/slides/slide2.xml':slide('会场安排 0008')
  })
}
const fixtures={docx:word(),xlsx:workbook(),pptx:presentation()}
function invoke(args) {
  const proc=spawnSync(exe,[path.join(dir,'journal')],{
    input:JSON.stringify(args)+'\n',encoding:'utf8',windowsHide:true,cwd:path.dirname(exe),
    timeout:210000,maxBuffer:8*1024*1024,env:{...process.env,OFFICEFLOW_CONTROL:'',OFFICEFLOW_TEST_MODE:'0',OFFICEFLOW_TEST_CRASH:''}
  })
  if(proc.error) throw proc.error
  if(proc.status!==0) throw Error('引擎退出码 '+proc.status)
  const reply=JSON.parse(proc.stdout.trim())
  if(!reply.ok)throw Error(reply.error)
  return reply.result
}
async function run() {
  const records=[]
  const exeNames={docx:'WINWORD.EXE',xlsx:'EXCEL.EXE',pptx:'POWERPNT.EXE'}
  const report={engine,created:new Date().toISOString(),engineDigest:sha(fs.readFileSync(path.join(path.dirname(exe),'OfficeFlow.Engine.dll'))),records}
  console.log('结果目录',dir)
  for(const [ext,input] of Object.entries(fixtures)){
    const product=engine==='word'?path.join(process.env.ProgramFiles,'Microsoft Office/root/Office16',exeNames[ext]):process.env.OFFICEFLOW_SOFFICE
    const appVersion=version(product)
    const thumbs=[]
    for(const mode of ['standalone','workflow']){
      if(cases.length&&!cases.includes(ext+'-'+mode))continue
      const output=path.join(dir,mode,ext)
      const config={action:'officePdf',files:[input],output,options:{engine}}
      const record={ext,mode,appVersion,inputDigest:sha(fs.readFileSync(input)),ok:false}
      const started=Date.now()
      try{
        const result=mode==='standalone'?invoke({op:'run',...config}):await execute(config,invoke,()=>{},()=>false)
        const item=result.items[0]
        record.reason=item.reason
        if(result.status!=='done'||result.items.length!==1||item.state!=='done'||!item.file)throw Error(item.reason||result.summary)
        if(!item.reason.includes(engine==='word'?'Microsoft Office':'LibreOffice'))throw Error('无法核对实际引擎名称。')
        const pdf=path.join(output,item.file)
        const data=fs.readFileSync(pdf)
        if(!data.subarray(0,5).equals(Buffer.from('%PDF-'))||!data.subarray(-1024).includes(Buffer.from('%%EOF'))) throw Error('PDF 不完整。')
        record.bytes=data.length
        record.outputDigest=sha(data)
        record.elapsedMs=Date.now()-started
        const view=invoke({op:'pdfPreview',files:[pdf],options:{}})
        if(view.total!==2||view.pages.length!==2)throw Error('预期导出两页，实际 '+view.total+' 页。')
        record.pages=view.pages.map(({page,width,height,image})=>{
          const bytes=Buffer.from(image.split(',')[1],'base64')
          fs.writeFileSync(path.join(output,page+'.png'),bytes,{flag:'wx'})
          return {page,width,height,digest:sha(bytes)}
        })
        if(record.pages[0].digest===record.pages[1].digest)throw Error('两页预览不应完全相同。')
        thumbs.push(JSON.stringify(record.pages))
        if(thumbs.length===2&&thumbs[0]!==thumbs[1])throw Error('两入口导出预览存在差异，请复核。')
        if(sha(fs.readFileSync(input))!==record.inputDigest)throw Error('输入内容改变。')
        record.ok=true
      }catch(error){ record.error=error.message; process.exitCode=1 }
      records.push(record)
      fs.writeFileSync(path.join(dir,'matrix.json'),JSON.stringify(report,null,2))
      console.log(engine,ext,mode,record.ok?'通过':record.error, record.elapsedMs)
    }
  }
}
run().catch(error=>{console.error(error.message);process.exitCode=1})
