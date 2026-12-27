import React,{useState,useEffect,useRef} from 'react'
import {LayoutGrid, Blocks, Workflow, History, CheckCircle2, AlertCircle, ArrowRight, ChevronRight, ChevronLeft, Laptop, CircleHelp, Search, X, RotateCcw, FolderOpen, Clock3, Plus, ArrowUpRight, FileSpreadsheet, FileText, Settings2, Timer, ListFilter, Sparkles, ArrowDown, ArrowUp, Play, BookOpen, Info, RefreshCcw, FilePlus2, Download, LockKeyhole, PanelsTopLeft, Check, ArrowUpRightSquare, ShieldCheck, SlidersHorizontal, CircleCheck, Zap} from 'lucide-react'
import FlowEditor from './flow/FlowEditor'
import {catalog,toolById,client,initial,scenes,status,baseName,type Config,type Info as SystemInfo,type Batch,type Tool, type Row,type Options} from './catalog'
import {Illustration} from './Illustrations'
import './app.css'
import {Additional,Chain,Preview,Evidence,RecordTools} from './Extras'

const pages=[['home','工作台',LayoutGrid],['tools','全部工具',Blocks],['flow','工作流',Workflow],['history','任务记录',History]] as const
const getTime=(s:string)=>new Date(s).toLocaleString('zh-CN',{hour12:false,month:'numeric',day:'numeric',hour:'2-digit',minute:'2-digit'})
function explain(message:string) {
 if(/cannot access the file|being used by another process|sharing violation|EBUSY|文件被占用|另一个进程|进程正在使用/i.test(message))return '文件正在使用，请关闭占用它的程序，或换一个输出目录后重试。'+message
 if(/disk full|no space|ENOSPC|磁盘空间|空间不足|not enough space/i.test(message))return '可用空间不足，请释放磁盘空间或选择其他磁盘。'+message
 if(/Access.*denied|EPERM|EACCES|EROFS|read.only|权限|拒绝访问|只读/i.test(message))return '无法写入，请选择有写入权限的普通目录。'+message
 if(/already exists|cannot create a file|目录.*同名|已存在同名/i.test(message))return '目标位置已有同名文件，请换一个结果文件夹。'+message
 return message
}
const errorText=(e:unknown)=>explain(e instanceof Error?e.message:'操作失败，请检查文件。')
function ToolIcon({t}:{t:Tool}){return <span className={'tileicon tone-'+t.tone}><t.icon size={21} strokeWidth={1.8}/></span>}
function ToolGrid({list,open,compact=false}:{list:Tool[];open:(id:string)=>void;compact?:boolean}){
 return <div className={compact?'shortcuts':'tools-grid'}>{list.map(t=><button key={t.id} className="tool" onClick={()=>open(t.id)} title={t.sub}><ToolIcon t={t}/><span><b>{t.title}</b>{!compact&&<small>{t.sub}</small>}</span></button>)}</div>
}
function HistoryList({jobs,onOpen,start}:{jobs:Batch[];onOpen:(b:Batch)=>void;start:()=>void}){
 return jobs.length?<div className="records">{jobs.map(b=>{
 const t=toolById(b.action)
 return <button key={b.id} onClick={()=>onOpen(b)} className="record">
 <ToolIcon t={t}/><span className="rec-title"><b>{b.phase||t.title}</b><small>{baseName(b.output)}</small></span>
 <span className={'badge '+b.status}>{status(b)}</span><span className="muted">{b.added||0} 个新文件</span><time>{getTime(b.created)}</time><ChevronRight size={15}/>
 </button>})}</div>:<div className="empty-record"><div className="empty-symbol"><History size={21}/></div><div><b>还没有任务记录</b><small>试试三行示例名单，看看如何生成通知书并补齐缺项。</small></div><button className="outline" onClick={start}>体验示例 <ArrowRight size={15}/></button></div>
}
const groups=['全部','场景','表格','文档','PDF','图片','文件']
const instructions:Record<string,string>={
 notice:'首行为列名，正文与文件名中的双花括号对应列名。建议使用编号、姓名、单位、报到地点四列。',
 archive:'名单需含编号、姓名。附件请按“编号_照片.jpg、编号_申请表.pdf、编号_证明.pdf”命名。',
 monthly:'每份表格首行需含单据编号、部门、项目、金额。冲突时生成草稿与核对表。',
 compare:'依次选取原表和新表，首行需包含编号列。仅处理第一个工作表。',
 officePdf:'请选择已安装且可用的导出组件。为保护正在编辑的文档，原生导出前需关闭对应 Office 应用。',
 invoice:'从文件提取发票候选字段。请对照原票确认金额和日期，结果不能用于验真。',
 photo:'按指定尺寸裁剪照片，尝试在目标体积内保留画质。导出后请检查人脸位置与背景。',
 pdfPpt:'每页生成一张图片式幻灯片，文字不能单独修改。不同长宽比的页面会居中留白。',
 pdfPages:'使用英文逗号分隔页码，范围用短横线。例如 3,1,2-4，表示按第 3、1、2、3、4 页的顺序另存。',
 pdfCompress:'压缩效果取决于原稿。对于已压缩的文件，可能无法再缩小。',
 resize:'只填一边即可等比例缩放，同时指定宽高时按中心裁剪。留空保留原始尺寸。',
 pdfExcel:'输出为需要核对的候选表，特别留意跨页表头、合并单元格和负号。',
 pdfWord:'主要恢复可编辑文字。扫描件可使用 Windows OCR 或本地 Tesseract，复杂版式可能发生变化。'
}
function TaskForm({cfg,set,busy,run,demo,err,report,info}:{cfg:Config;set:(x:Config)=>void;busy:boolean;run:()=>void;demo:()=>void;err:string;report:(s:string)=>void;info?:SystemInfo}){
 const a=cfg.action,t=toolById(a),o=cfg.options,scene=t.group==='场景'
 const opt=(k:string,v:unknown)=>set({...cfg,options:{...o,[k]:v}})
 async function pick(kind:string){
   try{
    const files=await client.select(kind==='files'||kind==='template'?'file':'directory',kind==='files'?t.ext:kind==='template'?['docx']:[],kind==='files'&&t.multi)
    if(!files.length)return
    const v={...cfg,[kind]:kind==='files'?(t.multi?[...new Set([...cfg.files,...files])]:files):files[0],fix:undefined,example:undefined}
    set(kind==='files'||kind==='template'?{...v,options:{...o,rowEdits:{}}}:v)
   }catch(e){report(errorText(e))}
 }
 const text=(key:string,label:string,ph='',type='text')=><label className="field">{label}<input type={type} value={o[key]??''} placeholder={ph} onChange={e=>opt(key,e.target.value)}/></label>
 const select=(key:string,label:string,values:string[][])=><label className="field">{label}<select value={o[key]} onChange={e=>opt(key,e.target.value)}>{values.map(([v,l])=><option key={v} value={v}>{l}</option>)}</select></label>
 const folder=(k:'output'|'folder'|'template',label:string)=> <div className="filebar">
 <button type="button" className="pick" onClick={()=>pick(k)}><FolderOpen size={17}/><span title={cfg[k]}>{cfg[k]||label}</span><b>{cfg[k]?'更换':'浏览'}</b></button>
 {k==='template'&&cfg[k]&&<button className="square" title="使用文字模板" onClick={()=>set({...cfg,template:'',options:{...o,outputFormat:'pdf'}})}><X size={17}/></button>}
 </div>
 const move=(i:number,d:number)=>{const next=[...cfg.files]; [next[i+d],next[i]]=[next[i],next[i+d]];set({...cfg,files:next})}
 const opts=['archive','groupZip','invoice','merge','compare','sheetClean','sheetSplit','sheetCheck','pptFont','pptImages','pptLong','pdfRotate','wordStyle','wordCheck','pptMerge','pptSplit','officeUpgrade','recipientMark','notice','pdfWatermark','imageWatermark','officePdf','resize','photo','replace','rename','pdfWord','pdfExcel','ocr','monthly','pdfPages'].includes(a)
 return <div className="page task">
  <div className="job-intro"><ToolIcon t={t}/><div><h1>{t.title}</h1><p>{t.sub}</p></div>{scene&&<button className="outline" onClick={demo} disabled={busy}><FilePlus2 size={16}/>载入示例</button>}</div>
  {cfg.example&&<div className="tip"><Info size={16}/>已载入虚构样本。处理后可在结果页补正示例，也可打开样例目录查看原文件。<button className="link" onClick={()=>client.show(cfg.example!).catch(e=>report(errorText(e)))}>打开样例目录</button></div>}
  {o.rowFilter&&<div className="tip"><Workflow size={16}/>按工作流筛选「{o.rowFilter.column}」列，未命中项将跳过。</div>}
  <div className={'form-grid'+(!opts?' single':'')}>
   <section className="panel">
   <h3>{a==='archive'||a==='notice'?'选择名单':'输入文件'}</h3>
   <button className="upload" disabled={busy} onClick={()=>pick('files')}><span className="upl-icon"><FilePlus2 size={22}/></span><b>{cfg.files.length?(t.multi?'继续添加文件':'重新选择文件'):'点击选择文件'}</b><small>{t.ext.length?t.ext.join(' / ').toUpperCase():'任意普通文件'}{t.multi?'，支持多选':''}</small></button>
   {cfg.files.length>0&&<div className="chosen">{cfg.files.map((p,i)=><div key={p}><FileText size={16}/><span title={p}>{baseName(p)}</span>
    {t.multi&&<><button title="上移" disabled={!i} onClick={()=>move(i,-1)}><ArrowUp size={14}/></button><button disabled={i===cfg.files.length-1} title="下移" onClick={()=>move(i,1)}><ArrowDown size={14}/></button></>}
    <button title="移除" onClick={()=>set({...cfg,files:cfg.files.filter(q=>q!==p)})}><X size={14}/></button>
   </div>)}</div>}
   {instructions[a]&&<p className="hint">{instructions[a]}</p>}
   {a==='archive'&&<><h3>材料文件夹</h3>{folder('folder','选择装有全部附件的目录')}</>}
   <Preview cfg={cfg} set={set} report={report}/>
   <h3>输出位置</h3>{folder('output','选择结果文件夹')}
   <p className="hint">保留输入原件。同名文件如有差异，将另存或提示核对。</p>
   </section>
   {opts&&<section className="panel settings"><h3>处理设置</h3>
   <Additional action={a} options={o} set={opt}/>
   {a==='notice'&&<>
     <label className="field">Word 模板（可选）</label>{folder('template','选取 .docx 或使用下方正文')}
     {!cfg.template&&<label className="field">通知正文<textarea rows={7} value={o.templateText} onChange={e=>opt('templateText',e.target.value)}/></label>}
     {text('namePattern','文件名规则（不含扩展名）')}
     {(cfg.template||o.outputFormat==='both')&&<label className="checkline"><input type="checkbox" checked={o.outputFormat==='both'} onChange={e=>opt('outputFormat',e.target.checked?'both':'pdf')}/>另存 Word 副本（需 DOCX 模板）</label>}
   </>}
   {(a==='notice'||a==='officePdf')&&<>
   {select('engine','导出方式',[['builtin',a==='notice'?'内置排版 · 离线生成 PDF':'内置 LibreOffice 组件'],['word','Microsoft Office 原生导出'],['libreoffice','LibreOffice']])}
   {o.engine==='builtin'&&a==='notice'&&<p className="hint">内置排版将按文字重新布局。需要保留复杂模板版式时请使用原生导出。</p>}
   {o.engine==='libreoffice'&&!info?.libre&&<p className="hint">标准安装目录未检测到 LibreOffice，需要本机有可用组件。</p>}</>}
   {a==='monthly'&&<>{text('idColumn','单据编号列','自动识别')}{text('amountColumn','金额列','自动识别')}{text('projectColumn','项目列','自动识别')}{text('departmentColumn','部门列','自动识别')}</>}
   {['pdfWatermark','imageWatermark'].includes(a)&&text('text','水印文字')}
   {a==='pdfPages'&&text('pages','页码和顺序','例如 3,1,2-4')}
   {['ocr','pdfWord','pdfExcel'].includes(a)&&<p className="hint">优先读取文字层。扫描识别使用本机 Windows OCR 或离线 Tesseract 组件。</p>}
   {a==='replace'&&<>{text('search','查找文字')}{text('replacement','替换为','留空将删除匹配文字')}<p className="hint">仅替换同一段落中的文字，结果另存副本。请检查跨样式位置的排版。</p></>}
   {a==='rename'&&<>{text('prefix','名称前缀')}<p className="hint">示例　{o.prefix||'材料'}001.pdf</p></>}
   {['ocr','pdfWord','pdfExcel'].includes(a)&&select('language','识别语言',[['auto','自动 · 优先中文'],['zh','中文'],['en','英文'],['offline','本地 Tesseract']])}
   {['resize','photo'].includes(a)&&<><div className="field-pair">{text('width','宽度（px）','原宽','number')}{text('height','高度（px）','原高','number')}</div>
   {a==='photo'?<div className="field-pair">{text('minKB','最小 KB','','number')}{text('maxKB','最大 KB','','number')}</div>:select('format','目标格式',[['jpg','JPG'],['png','PNG']])}
   {o.format==='jpg'&&text('quality','JPEG 质量（15 到 100）','','number')}{select('rotate','顺时针旋转',[['0','保持原方向'],['90','90°'],['180','180°'],['270','270°']])}</>}
   </section>}
  </div>
  <Chain cfg={cfg} set={set} report={report}/>
  {err&&<div className="warn" role="alert"><AlertCircle size={16}/>{err}</div>}
  <div className="form-footer"><span><LockKeyhole size={14}/>文件只在本机处理</span><button className="primary" disabled={busy} onClick={run}>{busy?<RefreshCcw className="spin" size={16}/>:<Play size={16}/>} {busy?'正在处理，请稍候':'开始处理'}</button></div>
 </div>
}

function Result({job,back,canRetry,fix,undo,open,busy,err,amend,restore,forget,report}:{restore:(c:Config)=>void;forget:()=>void;report:(e:string)=>void;job:Batch;back:()=>void;canRetry:boolean;fix?:()=>void;undo:()=>void;open:()=>void;busy:boolean;err:string;amend:(key:string,values:Options)=>void}){
 const [row,setRow]=useState<Row>(),[changes,setChanges]=useState<Options>({})
 const [filter,setFilter]=useState('all'),[limit,setLimit]=useState(80)
 const rows=job.items||[],recheck=rows.filter(i=>i.state==='review').length
 const filtered=rows.filter(t=>filter==='all'||t.state===filter)
 return <div className="page result">
 <div className="job-intro"><ToolIcon t={toolById(job.action)}/><div><h1>{toolById(job.action).title}</h1><p>{getTime(job.created)}　{job.output}</p></div>
 <button className="primary" onClick={open}><FolderOpen size={16}/>打开输出目录</button></div>
 <div className="result-line"><span className={'badge '+job.status}>{status(job)}</span><b>新增 {job.added||0} 份</b><span>复用 {job.reused||0} 份</span><span>{recheck} 项待核对</span></div>
 <p className="hint">{explain(job.summary||'')}{!!job.previews&&' · '+job.previews+' 份预览在「待核对」子目录'}</p>
 {job.kept?.length?<p className="warn">已保留 {job.kept.join('、')}</p>:null}
 {fix&&job.status!=='undone'&&<div className="tip"><Info size={17}/>这是虚构的演示批次。可以补正一项异常，查看重试结果。<button className="link" disabled={busy} onClick={fix}>补正示例并重试 <RefreshCcw size={13}/></button></div>}
 <div className="result-actions"><div className="tabs">{[['all','全部'],['review','待核对'],['done','已完成'],['skipped','已跳过']].map(([k,v])=><button className={filter===k?'selected':''} onClick={()=>setFilter(k)} key={k}>{v}</button>)}</div>
 <div>{job.status!=='undone'&&(!!job.added||job.canUndo)&&<button className="outline" disabled={busy} onClick={undo}><RotateCcw size={15}/>撤销输出</button>}<button className="outline" disabled={busy} onClick={back}>{canRetry?'调整并重试':'创建同类任务'}</button></div></div>
 {err&&<div className="warn">{err}</div>}
 <RecordTools job={job} restore={restore} forget={forget} report={report}/>
 <div className="results-table"><div className="table-head"><span>来源 / 编号</span><span>处理状态</span><span>说明</span><span>输出文件</span></div>
 {filtered.slice(0,limit).map((it,i)=><div key={i}><span>{it.label}<small>{it.key}</small></span><span><em className={'badge '+it.state}>{it.state==='review'?'待核对':it.state==='skipped'?'已跳过':it.unchanged||it.cached?'已复用':'已完成'}</em></span><span>{it.reason?explain(it.reason):'—'}</span><span><Evidence row={it} id={job.id}/>{canRetry&&!!it.missing?.length&&it.rowId&&job.status!=='undone'?<button className="link" onClick={()=>{setRow(it);setChanges(it.values||{})}}>{it.values?'核对本行':'补填本行'} <ChevronRight size={14}/></button>:it.file||'—'}</span></div>)}
 {!filtered.length&&<p className="nothing">没有对应记录</p>}
 {limit<filtered.length&&<button className="outline" onClick={()=>setLimit(limit+80)}>查看更多</button>}
 </div>
 {row&&<div className="backdrop"><section className="dialog" role="dialog" aria-modal="true">
 <button className="square close" onClick={()=>setRow(undefined)} aria-label="关闭"><X size={17}/></button>
 <h2>{row.values?'核对':'补齐'} {row.label} 的资料</h2><p>{row.key}。本次修正仅用于生成结果，原件保持不变。</p><Evidence row={row} id={job.id}/>
 {row.missing?.map(k=><label className="field" key={k}>{k}<input value={changes[k]||''} onChange={e=>setChanges({...changes,[k]:e.target.value})}/></label>)}
 <button className="primary" disabled={busy||row.missing?.some(k=>!changes[k]?.trim())} onClick={()=>{amend(row.rowId!,changes);setRow(undefined)}}>补齐并重新处理</button>
 </section></div>}
 </div>
}

export function App(){
 const [view,V]=useState('home'),[origin,O]=useState('home'),[query,Q]=useState(''),[group,G]=useState('全部')
 const [jobs,H]=useState<Batch[]>([]),[cfg,C]=useState<Config>(initial('notice')),[job,J]=useState<Batch>()
 const [busy,B]=useState(false),[error,E]=useState(''),[info,I]=useState<SystemInfo>(),[modal,M]=useState('')
 const [fromRun,F]=useState(false),[runError,setRunError]=useState('')
 const [step,P]=useState<{step:string,index:number,total:number}>(),[control,K]=useState(''),[running,R]=useState(false)
 useEffect(()=>client?.progress(P),[])
 const signal=async(c:string)=>{try{if(await client.control(c))K(c)}catch(e){E(errorText(e))}}
 const content=useRef<HTMLDivElement>(null),search=useRef<HTMLInputElement>(null)
 const update=async()=>{if(client)try{H(await client.task({op:'history'}));setRunError('')}catch(e){setRunError(errorText(e))}}
 useEffect(()=>{if(client){client.info().then(I).catch(e=>E(errorText(e)));update()}
 const key=(e:KeyboardEvent)=>{
   if(e.key==='Escape')M('')
   if((e.ctrlKey||e.metaKey)&&e.key.toLowerCase()==='k'){e.preventDefault();if(document.querySelector('.running, .backdrop'))return;go('tools');setTimeout(()=>search.current?.focus())}
 }
 window.addEventListener('keydown',key);return ()=>window.removeEventListener('keydown',key)
 },[])
 useEffect(()=>{content.current?.scrollTo(0,0)},[view])
 function go(v:string){if(busy)return;V(v);E('');Q('');G('全部');M('');if(['home','history'].includes(v))update()}
 function open(a:string,opts:Options={}){O(view);C(initial(a,opts));go('task')}
 function onJob(b:Batch){J(b);F(false);O(view);go('result')}
 async function demo(quick=false){
   const v=quick?initial('notice'):cfg
   if(quick){C(v);O('home');go('task')}
   E('');B(true)
   try {C({...v,...await client.task({op:'example',action:v.action})})}catch(e){E(errorText(e))}finally{B(false)}
 }
 async function run(repair=false,override?:Config){
   if(!cfg.files.length||!cfg.output||cfg.action==='archive'&&!cfg.folder){E('请选择输入文件、所需材料和输出文件夹。');return}
   B(true);E('');R(true);P(undefined);K('')
   try{
    let current=override||cfg
    if(repair){current={...cfg,...await client.task({op:'repair',example:cfg.example})};C(current)}
    const result=await client.task({...current,op:'run',requestId:crypto.randomUUID()})
    J(result);F(true);V('result');await update()
   }catch(e){E(errorText(e));await update()}finally{B(false);R(false)}
 }
 async function undo(){
   B(true);try{const v=await client.task({op:'undo',id:job!.id});if(v)J(v);await update()}catch(e){E(errorText(e))}finally{B(false)}
 }
 const manage=async(key:string,method:string)=>{
    try{B(true);E('');P(undefined);K('');await client.task({op:'component',key,method});I(await client.info())}catch(e){E(errorText(e))}finally{B(false)}
 }
 const review=jobs.filter(b=>b.status==='review').length
 const matches=catalog.filter(t=>(group==='全部'||t.group===group)&&[t.title,t.group,t.sub,t.id,...t.ext].join(' ').toLowerCase().includes(query.trim().toLowerCase()))
 const label=pages.find(([k])=>k===view)?.[1]||(view==='task'?'新建任务':'处理结果')
 return <div className="layout">
 <aside className="rail" inert={busy}>
  <div className="brand"><img src="./logo.svg" alt=""/><div>纸舟 <span>OfficeFlow</span></div></div>
  <nav>{pages.map(([key,title,Icon])=><button key={key} disabled={busy} className={view===key||(['task','result'].includes(view)&&origin===key)?'active':''} onClick={()=>go(key)}><Icon size={18}/>{title}{key==='history'&&review>0&&<small>{review}</small>}</button>)}</nav>
  <div className="nav-label">快捷入口</div>
  <div className="quick">{scenes.map(id=>{const t=toolById(id);return <button key={id} disabled={busy} onClick={()=>open(id)}><i className={'dot tone-'+t.tone}/>{t.title}</button>})}</div>
  <div className="rail-bottom">
   <button onClick={()=>M('help')}><CircleHelp size={18}/>使用帮助</button>
   <button onClick={()=>M('about')}><Settings2 size={18}/>组件与版本</button>
   <div className="device"><div><Laptop size={19}/><i/></div><span><b>本地工作区</b><small>文件留在此设备</small></span></div>
  </div>
 </aside>
 <main className="shell" inert={busy}>
  <div className="appbar">
   <div className="crumb">{['task','result'].includes(view)?<><button disabled={busy} onClick={()=>go(origin)}><ChevronLeft size={17}/>{pages.find(p=>p[0]===origin)?.[1]||'返回'}</button><ChevronRight size={14}/></>:<PanelsTopLeft size={17}/>}<strong>{label}</strong></div>
   <div className="bar-right"><label className="search"><Search size={16}/><input ref={search} placeholder="搜索工具" value={query} disabled={busy} onChange={e=>{Q(e.target.value);V('tools');G('全部')}}/>{query?<button onClick={()=>Q('')} title="清空"><X size={16}/></button>:<kbd>Ctrl K</kbd>}</label>
   <button className="square" title="使用帮助" onClick={()=>M('help')}><CircleHelp size={19}/></button></div>
  </div>
  <div className={'scroll '+(view==='flow'?'flow-screen':'')} ref={content}>
  {view==='home'&&<div className="page home">
    <div className="home-header"><div><h1>选择一项办公任务</h1><p>使用现成流程批量处理文件，遇到异常再核对。</p></div><button className="primary" onClick={()=>go('flow')}><Workflow size={17}/>编排工作流</button></div>
    <div className="scenes">{scenes.map(s=>{const t=toolById(s);return <button key={s} className={'scene tone-'+t.tone} onClick={()=>open(s)}>
      <span><strong>{t.title}</strong><small>{s==='notice'?'导入名单，逐人生成 PDF':s==='archive'?'核对材料，按人整理打包':'汇总多份回件，标记冲突'}</small></span>
      <Illustration scene={s}/><span className="begin">开始任务 <ArrowRight size={15}/></span>
    </button>})}</div>
    <div className="section-title"><h2>常用工具</h2><button className="more" onClick={()=>go('tools')}>全部工具 <ChevronRight size={15}/></button></div>
    <ToolGrid compact list={catalog.slice(3,11)} open={open}/>
    <div className="section-title"><h2>最近任务</h2><button className="more" onClick={()=>go('history')}>查看全部 <ChevronRight size={15}/></button></div>
    {runError?<p className="warn">{runError}</p>:<HistoryList jobs={jobs.slice(0,4)} onOpen={onJob} start={()=>demo(true)}/>}
  </div>}
  {view==='tools'&&<div className="page">
   <div className="home-header"><div><h1>{query?'搜索结果':'全部工具'}</h1><p>选择本地文件，处理后另存副本。</p></div></div>
   <div className="tabs">{groups.map(g=><button key={g} className={g===group?'selected':''} onClick={()=>G(g)}>{g}</button>)}</div>
   <ToolGrid list={matches} open={open}/>{!matches.length&&<div className="nothing">未找到对应工具，请换一个关键词。</div>}
  </div>}
  {view==='flow'&&<FlowEditor onRun={open} onPipeline={steps=>{if(!steps.length)return;O('flow');C({...initial(steps[0].action,steps[0].options),pipeline:steps.slice(1).map(s=>({action:s.action,options:initial(s.action,s.options).options}))});go('task')}}/>}
  {view==='task'&&<TaskForm cfg={cfg} set={c=>{C(c);E('')}} run={()=>run()} busy={busy} err={error} report={E} demo={()=>demo()} info={info}/>}
  {view==='history'&&<div className="page"><div className="home-header"><div><h1>任务记录</h1><p>查看最近 80 次本地处理结果，检查异常或撤销输出。</p></div><button className="outline" onClick={update}><RefreshCcw size={15}/>刷新</button></div>
    {runError?<p className="warn">{runError}</p>:<HistoryList jobs={jobs} onOpen={onJob} start={()=>demo(true)}/>}</div>}
  {view==='result'&&job&&<Result key={job.id} job={job} restore={c=>{O('history');C(c);go('task')}} forget={()=>{H(items=>items.filter(b=>b.id!==job.id));go('history')}} report={E} back={()=>{if(!fromRun)C(initial(job.action));go('task')}} canRetry={fromRun} undo={undo} fix={fromRun&&cfg.fix?()=>run(true):undefined} amend={(key,values)=>{const next={...cfg,fix:'',options:{...cfg.options,rowEdits:{...cfg.options.rowEdits,[key]:{...cfg.options.rowEdits?.[key],...values}}}};C(next);run(false,next)}} open={()=>client.show(job.output).catch(e=>E(errorText(e)))} err={error} busy={busy}/>}
  </div>
 </main>
 {busy&&<div className="running" role="status"><RefreshCcw className="spin" size={18}/>{control==='cancel'?'正在安全停止…':control==='pause'&&step?.step!=='已暂停'?'将在下一步暂停':step?step.step+'　'+step.index+' / '+step.total:'正在本机处理…'}{running&&control!=='cancel'&&<><button onClick={()=>signal(control==='pause'?'resume':'pause')}>{control==='pause'?'继续':'暂停'}</button><button onClick={()=>signal('cancel')}>停止</button></>}</div>}
 {modal&&<div className="backdrop" onClick={()=>M('')}><section className="dialog" role="dialog" aria-modal="true" aria-label={modal==='help'?'使用帮助':'组件与版本'} onClick={e=>e.stopPropagation()}>
 <button className="square close" aria-label="关闭" onClick={()=>M('')}><X size={18}/></button>
 {modal==='help'?<><h2>第一次用纸舟</h2><p>选择「批量通知书」，点「载入示例」。示例仅使用虚构资料，输出位置已自动填好。</p><p>点「开始处理」，两个正常条目会生成 PDF。第三人缺报到地点，点「补正示例并重试」就只会新增一份。</p><p>实际使用时，选择自己的文件与输出目录。任务记录可撤销本批次中没有被修改过的输出。使用共享模板前，请核对其中的规则。</p><button className="primary" onClick={()=>{M('');demo(true)}}>载入通知书示例</button></>:<>
 <div className="brand"><img src="./logo.svg" alt=""/>纸舟 OfficeFlow</div><p>{info?.edition} {info?.version}　·　Windows x64</p>
 <p>界面　Electron {info?.runtime}<br/>任务引擎　{info?.engine?'已就绪':'未检测到'}<br/>Office 标准路径　{['Word','Excel','PowerPoint'].filter((_,i)=>info?.office?.[i]).join('、')||'未检测到'}<br/>LibreOffice 标准路径　{info?.libre?'已找到':'未检测到'}</p>
 <p>安装检测不代表可用授权。通知书内置排版无需 Office。扫描识别使用 Windows 语言组件，识别内容需复核。</p>
 {info?.components?.map(comp=><section className="component" key={comp.id}><b>{comp.title}</b><small>{comp.version} · {comp.ready?'可用':comp.shipped?'已随包提供，初次使用自动展开':'未安装'}</small>
  <div className="extra-actions">{comp.shipped?<button disabled={busy} className="link" onClick={()=>manage(comp.id,'bundled')}>{comp.ready?'重新部署':'立即展开'}</button>:<button disabled={busy} className="link" onClick={()=>manage(comp.id,'download')}>按需下载</button>}
  <button disabled={busy} className="link" onClick={()=>manage(comp.id,'import')}>离线导入</button>
  {comp.rollback&&<button disabled={busy} className="link" onClick={()=>manage(comp.id,'rollback')}>回退至上一份</button>}</div></section>)}
 {error&&<p className="warn">{error}</p>}{busy&&<p>正在准备组件，请稍候…</p>}
 <small>本地任务数据保存在 {info?.data}</small></>}
 </section></div>}
 </div>
}
