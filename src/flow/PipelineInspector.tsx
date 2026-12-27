import {ChevronRight,Copy,GitBranch,Repeat2,Trash2,X} from 'lucide-react'
import {fieldsFor,rowActions,type Field} from './fields'
import {components,describeTypes,extensions,inputTypes,tools,type Filter,type Operation} from './pipeline'
import {canIterate,firstOnly,MAX_ITERATIONS,outputsFor} from './ports'
import {columns,needsValue,operators} from './workflow'
import type {PipelineModel} from './usePipeline'

function Control({field:f,value,change}:{field:Field;value:string;change:(s:string)=>void}) {
  if (f.kind==='flag') return <label className="ofw-check">
    <input type="checkbox" checked={value==='true'} onChange={e=>change(String(e.target.checked))}/>{f.title}</label>
  return <label>{f.title}{f.kind==='text'&&<small className="ofp-private">不保存</small>}
    {f.kind==='choice'?<select value={value} onChange={e=>change(e.target.value)}>
      {f.options!.map(([v,title])=><option key={v} value={v}>{title}</option>)}
    </select>:<input type={f.kind==='number'?'number':'text'} min={f.min} max={f.max}
      maxLength={f.kind==='pages'?256:240} placeholder={f.kind==='color'?'#FFFFFF':f.optional?'可留空':'请填写'}
      value={value} onChange={e=>change(e.target.value)}/>}
  </label>
}

function Settings({model:m,n}:{model:PipelineModel;n:Operation}) {
  const t=tools.get(n.action)!
  const patch=(v:Partial<Operation>)=>m.update(n.id,v)
  const local=m.draft.runtime[n.id]??{}
  const bind=(k:string,v:string)=>m.bind(n.id,k,v)
  const inputs=inputTypes(n.action)
  const exts=inputs.includes('*')?extensions:inputs
  const previous=m.draft.flow.links.find(([_,to])=>to===n.id)?.[0]
  const source=m.draft.flow.nodes.find(v=>v.id===previous)
  const suggested=source&&outputsFor(source.action,source.options).find(ext=>exts.includes(ext))
  const row=n.row
  const out=outputsFor(n.action,n.options)
  const independent=components(m.draft.flow).filter(part=>!part.includes(n)).map(part=>part[0])
  return <>
    <h3><span className={'ofw-symbol ofp-'+t.tone}><t.icon size={18}/></span>{t.title}</h3>
    <p>{t.sub}</p>
    <div className="ofp-ports"><span>接收</span><b>{describeTypes(inputs)}</b><span>生成</span>
      <b>{out.includes('*')?'保留格式':describeTypes(out)}</b></div>
    {firstOnly(n.action)&&<p>此工具只能作为第一步。运行配置中另选所需材料。</p>}
    {n.action==='pdfPpt'&&<p>输出为图片式幻灯片，文字不能单独编辑。</p>}
    {m.issue?.id===n.id&&<div className="ofw-fix">{m.issue.reason}</div>}
    <details className="ofp-rule" open={!!n.filter||!!row||n.each!==undefined}>
      <summary><GitBranch size={15}/>条件与循环</summary>
      <label>按文件筛选
        <select value={n.filter?.kind||''} onChange={e=>{
          const kind=e.target.value as Filter
          patch({filter:!kind?undefined:kind==='extension'?{kind,extension:suggested??(exts.includes('pdf')?'pdf':exts[0])}:{kind}})
        }}>
          <option value="">处理全部文件</option><option value="extension">扩展名是</option>
          <option value="nameContains">文件名包含</option><option value="nameExcludes">文件名不含</option>
        </select>
      </label>
      {n.filter?.kind==='extension'&&<label>扩展名<select aria-label="扩展名" value={n.filter.extension}
        onChange={e=>patch({filter:{kind:'extension',extension:e.target.value}})}>
        {exts.map(ext=><option key={ext} value={ext}>{ext.toUpperCase()}</option>)}
      </select></label>}
      {n.filter&&n.filter.kind!=='extension'&&<label>文件名关键词
        <input value={local.fileKeyword||''} placeholder="仅本次使用" maxLength={120} onChange={e=>bind('fileKeyword',e.target.value)}/>
      </label>}
      {rowActions.has(n.action)&&<label className="ofw-check"><input type="checkbox" checked={!!row}
        onChange={e=>patch({row:e.target.checked?{column:n.action==='monthly'?'金额':'姓名',op:'notEmpty'}:undefined})}/>按表格列筛选</label>}
      {row&&<>
        <label>判断列<select value={row.column} onChange={e=>patch({row:{...row,column:e.target.value as typeof row.column}})}>
          {columns.map(c=><option key={c}>{c}</option>)}</select></label>
        {row.column==='自定义列'&&<label>实际列名<input value={local.rowColumn||''} maxLength={80} onChange={e=>bind('rowColumn',e.target.value)}/></label>}
        <label>判断条件<select value={row.op} onChange={e=>patch({row:{...row,op:e.target.value as typeof row.op}})}>
          {Object.entries(operators).map(([op,label])=><option key={op} value={op}>{label}</option>)}</select></label>
        {needsValue(row.op)&&<label>比较值<input value={local.rowValue||''} maxLength={200} onChange={e=>bind('rowValue',e.target.value)}/></label>}
      </>}
      {(row||n.filter)&&<p>命中时继续。未命中项会跳过，不传给下一步。手填内容只用于本次处理。</p>}
      {canIterate(n.action)?<label className="ofw-check"><input type="checkbox" checked={n.each!==undefined}
        onChange={e=>patch({each:e.target.checked?100:undefined})}/><Repeat2 size={14}/>逐个文件处理</label>
        :<p>此工具需要整批处理，不能逐个文件循环。</p>}
      {n.each!==undefined&&<label>最多处理几个文件<input type="number" value={n.each||''}
        min={1} max={MAX_ITERATIONS} onChange={e=>patch({each:Number(e.target.value)})}/></label>}
    </details>
    {fieldsFor(n.action).map(f=><Control key={f.key} field={f}
      value={f.kind==='text'?local[f.key]??f.initial:n.options[f.key]}
      change={v=>f.kind==='text'?bind(f.key,v):patch({options:{...n.options,[f.key]:v}})}/>)}
    {out.length>0&&!m.draft.flow.links.some(([id])=>id===n.id)&&m.draft.flow.nodes.length>1&&
      independent
        .map(other=><button className="ofw-secondary" key={other.id} onClick={()=>m.link(n.id,other.id)}>
          连接到 {tools.get(other.action)!.title}<ChevronRight size={13}/></button>)}
  </>
}

export default function PipelineInspector({model:m}:{model:PipelineModel}) {
  const {selection,flow}=m.draft
  const n=flow.nodes.find(n=>n.id===selection)
  const edge=Array.isArray(selection)
  const title=(id:string)=>tools.get(flow.nodes.find(v=>v.id===id)!.action)!.title
  return <aside className="ofw-inspector">
    <div className="ofw-inspector-title"><strong>{n?'工具设置':edge?'步骤连线':'流程设置'}</strong>
      {(n||edge)&&<button aria-label="返回流程设置" title="返回流程设置" onClick={()=>m.select(null)}><X size={16}/></button>}
    </div>
    <div className="ofw-fields ofp-fields" key={n?.id??'flow'}>
      {n?<Settings model={m} n={n}/>:edge?<><h3>{title(selection[0])} → {title(selection[1])}</h3>
        <p>后一步仅接收实际生成的文件。删除连线可重新连接，未连接的步骤不能运行。</p></>:<>
        <label>流程名称<input maxLength={32} value={m.draft.name} onChange={e=>m.rename(e.target.value)}/></label>
        <p>名称只保存在本机。分享时会移除自填文字、路径及运行记录。</p>
        <p>点击工具自动接到末尾，也可拖入画布。点选连线删除后，从上一个工具的下端拖到下一个工具的上端。</p>
        <p>在各工具的「条件与循环」里筛选文件、逐个处理，或按表格列筛选记录。</p>
        {m.saved&&<>
          <button className="ofw-secondary" onClick={()=>m.save(true)}><Copy size={14}/>另存副本</button>
          <button className="ofw-secondary" onClick={m.removeSaved}><Trash2 size={14}/>{m.removing?'确认删除本机流程':'删除本机流程'}</button>
          {m.removing&&<button onClick={()=>m.setRemoving(false)}>取消删除</button>}
        </>}
        <div className="ofw-next">{components(flow).flat().map((task,i)=>
          <button key={task.id} onClick={()=>{m.select(task.id);m.focus()}}>{i+1}. {title(task.id)}<ChevronRight size={13}/></button>)}</div>
      </>}
    </div>
    {(n||edge)&&<div className="ofw-remove"><button onClick={m.remove}><Trash2 size={14}/>{edge?'删除连线':'删除步骤'}</button></div>}
  </aside>
}
