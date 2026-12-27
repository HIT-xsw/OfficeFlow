import React,{useState} from 'react'
import {client,baseName,toolById,initial,type Config,type Options,type Row,type Batch} from './catalog'
import {DocumentFields} from './DocumentFields'
import {DataFields} from './DataFields'
import {ImagePlus,FileSearch,RefreshCcw,Plus,Undo2,X} from 'lucide-react'
import './extras.css'

const message=(e:unknown)=>e instanceof Error?e.message:'操作失败，请重新选择输入文件。'
type Fields={action:string;options:Options;set:(k:string,v:any)=>void}
export function Additional({action:a,options:o,set}:Fields){
 return <>
  <DocumentFields action={a} options={o} set={set}/>
  <DataFields action={a} options={o} set={set}/>
  {a==='recipientMark'&&<label className="field">默认用途<input value={o.purpose||''} onChange={e=>set('purpose',e.target.value)}/><small>名单需有编号和姓名两列。若有用途列，使用每行的用途。</small></label>}
  {['imageWatermark','pdfWatermark','recipientMark'].includes(a)&&<label className="field">{a==='imageWatermark'?'水印':'文字'}不透明度 · {o.watermarkOpacity||32}%<input type="range" min={5} max={95} value={o.watermarkOpacity||32} onChange={e=>set('watermarkOpacity',e.target.value)}/></label>}
  {a==='resize'&&o.format!=='png'&&<label className="field">透明背景转为<input type="color" value={o.background||'#ffffff'} onChange={e=>set('background',e.target.value)}/></label>}
 </>
}

type Props={cfg:Config;set:(c:Config)=>void;report:(s:string)=>void}
export function Chain({cfg,set}:Props){
 if(!cfg.pipeline?.length)return null
 const pipeline=cfg.pipeline
 return <section className="panel settings chain">
  <h3>后续步骤</h3><p className="hint">每一步独立保存结果，只传递格式匹配且已完成的文件。需要核对的项目将留在任务记录中。</p>
  {pipeline.map(({action,options},i)=>{
   const o={...initial(action).options,...options}
   const opt=(k:string,v:any)=>set({...cfg,pipeline:pipeline.map((s,j)=>j===i?{action,options:{...o,[k]:v}}:s)})
   const input=(k:string,label:string)=><label className="field" key={k}>{label}<input value={o[k]||''} onChange={e=>opt(k,e.target.value)}/></label>
   return <details key={i} open={!!o.flowFilter||['replace','imageWatermark','pdfWatermark','rename','pdfPages'].includes(action)}>
     <summary>{i+2}　{toolById(action).title}</summary>
     {o.flowFilter&&<p className="hint">仅处理符合文件条件的输入 · {o.flowFilter.value}</p>}
     {action==='replace'&&<>{input('search','查找文字')}{input('replacement','替换为')}</>}
     {action==='rename'&&input('prefix','文件名前缀')}
     {action==='pdfPages'&&input('pages','页码与顺序')}
     {['imageWatermark','pdfWatermark'].includes(action)&&input('text','水印文字')}
     {['photo','resize'].includes(action)&&<div className="field-pair">{input('width','宽度')}{input('height','高度')}</div>}
     {action==='officePdf'&&<label className="field">转换组件<select value={o.engine} onChange={e=>opt('engine',e.target.value)}><option value="builtin">内置转换</option><option value="word">Microsoft Office</option></select></label>}
     <Additional action={action} options={o} set={opt}/>
   </details>
  })}
 </section>
}

export function Preview({cfg,set,report}:Props){
 const [view,V]=useState<any>(),[loading,L]=useState(false),[brush,mode]=useState(1),[size,S]=useState(4)
 const o=cfg.options,a=cfg.action
 const change=(patch:Options)=>{set({...cfg,options:{...o,...patch}});V(undefined)}
 const art=['photo','resize','imageWatermark','pdfWatermark','recipientMark'].includes(a)
 const table=cfg.files.length&&['notice','archive','monthly','sheetSplit','sheetCheck','sheetClean','merge','compare'].includes(a)
 const pdf=['pdfRotate','pdfPages','pdfMerge','pdfSplit','pdfImages','pdfPpt','pdfCompress','pdfWord','pdfExcel'].includes(a)
 const watermark=['imageWatermark','pdfWatermark','recipientMark'].includes(a)
 const doPreview=async()=>{
    L(true)
    try{
      const data=table?await client.task({op:'table',path:cfg.files[0]}):await client.task({...cfg,op:art?'artPreview':'pdfPreview'})
      V({...data,key:cfg.files[0],signature:JSON.stringify(cfg.options)})
    }catch(e){report(message(e))}finally{L(false)}
 }
 const pick=async(logo:boolean)=>{
  try{
    const paths=await client.select('file',logo?['jpg','jpeg','png']:['csv','xlsx'],false)
    if(paths[0]){V(undefined);set(logo?{...cfg,logo:paths[0]}:{...cfg,auxFiles:paths})}
  }catch(e){report(message(e))}
 }
 const paint=(e:React.PointerEvent<HTMLImageElement>)=>{
    if(!e.buttons||!o.photoBackground||a!=='photo'||(o.brush?.length||0)>=350)return
    const box=e.currentTarget.getBoundingClientRect()
    const x=(e.clientX-box.left)/box.width,y=(e.clientY-box.top)/box.height
    const p={x:+x.toFixed(4),y:+y.toFixed(4),r:size/100,erase:brush}
    const last=o.brush?.at(-1)
    if(last&&last.erase===brush&&Math.hypot(x-last.x,y-last.y)<size/350)return
    set({...cfg,options:{...o,brush:[...o.brush||[],p]}})
 }
 return <>
  {a==='rename'&&cfg.files.length>0&&<div className="mapping"><h3>改名预览</h3>{cfg.files.map((f,i)=><div key={i}>{baseName(f)} → {o.prefix?.trim()||'材料'}{String(i+1).padStart(3,'0')}{baseName(f).match(/\.[^.]+$/)?.[0]}</div>)}</div>}
  {a==='recipientMark'&&<button className="outline" onClick={()=>pick(false)}>{cfg.auxFiles?.length?baseName(cfg.auxFiles[0]):'选择收件名单（Excel 或 CSV）'}</button>}
  {watermark&&<div className="extra-actions"><button className="outline" onClick={()=>pick(true)}><ImagePlus size={16}/>{cfg.logo?baseName(cfg.logo):'添加图片水印'}</button>{cfg.logo&&<button className="link" onClick={()=>set({...cfg,logo:''})}>移除</button>}</div>}
  {a==='photo'&&<>
    <h3>规格和背景</h3>
    <div className="extra-actions">{[['一寸','295','413'],['小二寸','413','531'],['二寸','413','579']].map(([name,width,height])=><button className="outline" key={name} onClick={()=>change({width,height,brush:[]})}>{name}</button>)}</div>
    <div className="extra-actions">{[['原图',''],['白底','#ffffff'],['红底','#be2434'],['蓝底','#438edb']].map(([label,color])=><button key={label} className={o.photoBackground===color?'primary':'outline'} onClick={()=>change({photoBackground:color,brush:[]})}>{label}</button>)}</div>
    {o.photoBackground&&<label className="field">背景颜色容差 · {o.tolerance}<input type="range" min={10} max={150} value={o.tolerance} onChange={e=>change({tolerance:e.target.value})}/><small>适合纯色背景。从上方两角开始识别，复杂背景请手工修边。</small></label>}
    <div className="field-pair">{[['centerX','水平位置'],['centerY','垂直位置']].map(([k,n])=><label className="field" key={k}>{n}<input type="range" min="0" max="100" value={o[k]??50} onChange={e=>change({[k]:e.target.value,brush:[]})}/></label>)}</div>
    <label className="field">放大 · {o.zoom||1} 倍<input type="range" min="1" max="4" step=".05" value={o.zoom||1} onChange={e=>change({zoom:e.target.value,brush:[]})}/></label>
    <label className="checkline"><input type="checkbox" checked={!!o.printSheet} onChange={e=>change({printSheet:e.target.checked})}/>另存 6 寸打印拼版（300 dpi）</label>
  </>}
  {!!cfg.files.length&&(art||pdf||!!table)&&<div className="mini-preview">
   <button className="outline" disabled={loading} onClick={doPreview}><FileSearch size={15}/>{loading?'正在预览…':view?'刷新预览':table?'预览表头与前 14 行':'预览首个文件'}</button>
   {view&&view.key===cfg.files[0]&&<>
    {view.signature!==JSON.stringify(o)&&<p className="hint">设置已变化，请刷新预览。</p>}
    {view.rows?<div className="table-wrap"><table><tbody>{view.rows.map((r:string[],i:number)=><tr key={i}>{r.slice(0,40).map((s,j)=><td key={j}>{s}</td>)}</tr>)}</tbody></table></div>:null}
    {a==='photo'&&o.photoBackground&&<>
      <p className="hint">在下方拖动以修边，再刷新查看效果。批量时笔迹用于全部照片，建议单张操作。</p>
      <div className="extra-actions"><button className={brush?'primary':'outline'} onClick={()=>mode(1)}>涂背景</button><button className={!brush?'primary':'outline'} onClick={()=>mode(0)}>保留原图</button><button className="link" onClick={()=>set({...cfg,options:{...o,brush:[]}})}><Undo2 size={14}/>清除笔迹</button></div>
      <label className="field">笔刷大小<input type="range" min={1} max={14} value={size} onChange={e=>S(+e.target.value)}/></label>
    </>}
    {view.pages?.map((it:any,i:number)=><figure key={i}><div className="photo-box">
      <img src={it.image} alt={'预览 '+(i+1)} draggable={false} onPointerMove={paint} onPointerDown={paint}/>
      {a==='photo'&&o.brush?.map((p:any,j:number)=><i key={j} style={{left:p.x*100+'%',top:p.y*100+'%',width:p.r*200+'%',background:p.erase?o.photoBackground:'#26af93'}}/>)}
    </div><figcaption>{view.note||'第 '+it.page+' 页'}</figcaption></figure>)}
   </>}
  </div>}
 </>
}

export function RecordTools({job,restore,forget,report}:{job:Batch;restore:(x:Config)=>void;forget:()=>void;report:(e:string)=>void}){
 const [timeline,T]=useState<any[]>([])
 const task=async(op:string)=>{
  try{
    const data=await client.task({op,id:job.id})
    if(!data)return
    if(op==='resume')restore(data)
    if(op==='forget')forget()
    if(op==='events')T(data)
  }catch(e){report(message(e))}
 }
 return <><div className="extra-actions record-tools">
   {job.restorable&&<button className="link" onClick={()=>task('resume')}><RefreshCcw size={14}/>恢复任务设置</button>}
   <button className="link" onClick={()=>timeline.length?T([]):task('events')}>运行详情</button>
   <button className="link" onClick={()=>task('diagnostic')}>导出脱敏诊断</button>
   <button className="link" onClick={()=>task('forget')}>清除记录</button>
 </div>
 {timeline.length>0&&<div className="mapping">{timeline.map(e=><div key={e.seq}>{new Date(e.data.at).toLocaleTimeString()}　{e.data.step||({started:'开始',done:'完成',interrupted:'已中断',failed:'失败',review:'待核对'} as Record<string,string>)[e.data.status]}　{e.data.total?e.data.index+' / '+e.data.total:''}</div>)}</div>}
 </>
}

export function Evidence({row,id}:{row:Row;id:string}){
 const [img,show]=useState(''),[error,E]=useState('')
 if(!row.source)return null
 const open=async()=>{
  try{const v=await client.task({op:'source',id,path:row.source,page:row.page});if(v)show(v.pages[0].image)}
  catch(e){E(message(e))}
 }
 return <><button className="link" onClick={open}>查看原件 {row.page?'· 第 '+row.page+' 页':''}</button>
 {error&&<p className="warn">{error}</p>}
 {img&&<div className="backdrop" onClick={()=>show('')}><div className="dialog evidence"><button className="square close" aria-label="关闭"><X/></button><img src={img} alt="原件预览"/></div></div>}</>
}
