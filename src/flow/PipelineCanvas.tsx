import {memo,useEffect,useRef,useState} from 'react'
import {Background,Handle,MarkerType,Position,ReactFlow,ReactFlowProvider,useReactFlow,useViewport,
  type Node,type NodeProps,type Edge} from '@xyflow/react'
import {AlertCircle,ArrowDown,Check,FilePlus2,GitBranch,Maximize,Minus,Plus,Redo2,Repeat2,Search,Undo2,Waypoints,X} from 'lucide-react'
import {catalog} from '../catalog'
import {components,describeTypes,inputTypes,tools,type Operation} from './pipeline'
import {outputsFor} from './ports'
import type {PipelineModel} from './usePipeline'
import type {Point} from './workflow'

type CardNode=Node<{step:Operation;index:number;warning:boolean},'task'>
const types=['全部',...new Set(catalog.map(t=>t.group))]
const width=246
const cardTypes={task:memo(function Card({data,selected}:NodeProps<CardNode>) {
  const {step:n,index,warning}=data
  const t=tools.get(n.action)!
  const out=outputsFor(n.action,n.options)
  const condition=n.filter||n.row
  const output=out.includes('*')?'原格式':describeTypes(out)
  const detail=n.each?'逐个文件 · 最多 '+n.each+' 次':describeTypes(inputTypes(n.action))+' → '+output
  return <div className={'ofw-card ofp-card'+(selected?' is-active':'')+(warning?' is-issue':'')} data-action={t.id}>
    <Handle type="target" position={Position.Top} aria-label="上一步的输出"/>
    <span className={'ofw-symbol ofp-'+t.tone}><t.icon size={19}/></span>
    <div className="ofw-copy"><strong>{t.title}</strong>
      <span title={detail}>{n.each!==undefined&&<Repeat2 size={12}/>} {detail}</span>
    </div>
    {warning?<AlertCircle size={16} className="ofw-dot"/>:<span className="ofp-index">{index}</span>}
    {condition&&<div className="ofp-condition">
      <GitBranch size={13}/>{n.filter?.kind==='extension'?n.filter.extension!.toUpperCase():n.filter?'文件名':n.row!.column}
      <span>未命中 → 跳过</span></div>}
    {out.length>0 && <Handle type="source" position={Position.Bottom} aria-label="传给下一步"/>}
  </div>
})}

function Stage({model:m}:{model:PipelineModel}) {
  const {flow,selection,undo,redo}=m.draft
  const {fitView,zoomIn,zoomOut,screenToFlowPosition,setCenter}=useReactFlow<CardNode,Edge>()
  const {zoom}=useViewport()
  const box=useRef<HTMLDivElement>(null)
  const [moving,move]=useState<{id:string;position:Point}>()
  const [library,open]=useState(false)
  const [query,search]=useState('')
  const [group,category]=useState('全部')
  const list=catalog.filter(t=>(group==='全部'||group===t.group) &&
    (t.title+t.sub+t.group+t.id+t.ext.join('')).toLowerCase().includes(query.trim().toLowerCase()))
  const order=components(flow).flat()
  const nodes:CardNode[]=flow.nodes.map(n=>({
    id:n.id,type:'task',width,height:n.filter||n.row?94:72,selected:n.id===selection,
    data:{step:n,index:order.indexOf(n)+1,warning:n.id===m.issue?.id},
    position:moving?.id===n.id?moving.position:flow.layout[n.id],ariaLabel:tools.get(n.action)!.title,
  }))
  const edges:Edge[]=flow.links.map(([a,b])=>{
    const selected=Array.isArray(selection)&&a===selection[0]&&b===selection[1]
    const color=selected?'#147c60':'#88a79a'
    return {id:a+'-'+b,source:a,target:b,type:'smoothstep',selected,
      style:{stroke:color,strokeWidth:selected?3:2},markerEnd:{type:MarkerType.ArrowClosed,width:17,height:17,color}}
  })
  const fit=()=>fitView({padding:0.26,maxZoom:1.12,duration:100})
  const focus=()=>box.current?.focus({preventScroll:true})
  useEffect(()=>{
    if (!box.current) return
    const target=box.current
    let frame=0
    const adjust=()=>{
      cancelAnimationFrame(frame)
      frame=requestAnimationFrame(()=>{
        if (flow.nodes.length>5 && typeof selection==='string' && flow.layout[selection]) {
          const p=flow.layout[selection]
          setCenter(p.x+width/2,p.y+36,{zoom:0.92,duration:100})
        } else void fit()
      })
    }
    const observer=new ResizeObserver(adjust)
    observer.observe(target)
    adjust()
    return ()=>{observer.disconnect();cancelAnimationFrame(frame)}
  },[m.fit])
  return <div ref={box} className="ofw-canvas ofp-canvas" tabIndex={-1}
    onDragOver={e=>{if(e.dataTransfer.types.includes('application/x-paper-tool')) {e.preventDefault();e.dataTransfer.dropEffect='copy'}}}
    onDrop={e=>{
      const action=e.dataTransfer.getData('application/x-paper-tool')
      if(!tools.has(action)) return
      e.preventDefault()
      const p=screenToFlowPosition({x:e.clientX,y:e.clientY})
      m.add(action,{x:p.x-width/2,y:p.y-36})
      open(false)
      focus()
    }}>
    <div className="ofw-tools">
      <button className="ofw-add" aria-expanded={library} onClick={()=>open(!library)}><Plus size={16}/>添加工具</button>
      <i/>
      <button title="撤销" aria-label="撤销" disabled={!undo.length} onClick={()=>m.navigate('undo')}><Undo2 size={16}/></button>
      <button title="重做" aria-label="重做" disabled={!redo.length} onClick={()=>m.navigate('redo')}><Redo2 size={16}/></button>
      <button title="整理布局" aria-label="整理布局" onClick={m.arrange}><Waypoints size={16}/></button>
    </div>
    <div className="ofw-stage">
      <ReactFlow<CardNode,Edge> nodes={nodes} edges={edges} nodeTypes={cardTypes}
        minZoom={0.1} maxZoom={2} deleteKeyCode={null} multiSelectionKeyCode={null}
        onPaneClick={()=>{m.select(null);open(false);focus()}}
        onNodeClick={(_,n)=>{m.select(n.id);open(false);focus()}}
        onNodeDragStart={(_,n)=>{m.select(n.id);focus()}}
        onNodeDrag={(_,n)=>move({id:n.id,position:n.position})}
        onNodeDragStop={(_,n)=>{move(undefined);m.move(n.id,n.position)}}
        onEdgeClick={(_,e)=>{m.select([e.source,e.target]);focus()}}
        onConnect={({source,target})=>{m.link(source,target);focus()}}>
        <Background color="#cdd9d4" gap={20} size={1.2}/>
      </ReactFlow>
    </div>
    {!flow.nodes.length && !library && <div className="ofp-start">
      <span><FilePlus2 size={27}/></span>
      <strong>从一个工具开始</strong>
      <p>点击或拖入工具，下一步会接收上一步生成的文件。</p>
      <button onClick={()=>open(true)}><Plus size={16}/>选择第一个工具</button>
    </div>}
    {library&&<div className="ofw-library ofp-library">
      <div><strong>工具库</strong><button onClick={()=>open(false)} aria-label="收起工具"><X size={15}/></button></div>
      <div className="ofp-find"><Search size={15}/>
        <input aria-label="搜索工具" autoFocus placeholder="名称或格式" value={query} onChange={e=>search(e.target.value)}/>
        <select aria-label="工具分类" value={group} onChange={e=>category(e.target.value)}>
          {types.map(v=><option key={v}>{v}</option>)}
        </select>
      </div>
      {!list.length&&<p>没有匹配的工具，请试试其他名称。</p>}
      {list.map(t=><button key={t.id} draggable title={t.sub} data-tool={t.id}
        onDragStart={e=>{e.dataTransfer.setData('application/x-paper-tool',t.id);e.dataTransfer.effectAllowed='copy'}}
        onClick={()=>{m.add(t.id);open(false);search('');focus()}}>
        <span className={'ofw-symbol ofp-'+t.tone}><t.icon size={16}/></span>{t.title}<Plus size={13}/>
      </button>)}
    </div>}
    <div className="ofw-scale">
      <button onClick={()=>zoomOut()} aria-label="缩小"><Minus size={14}/></button>
      <button onClick={()=>fit()} title="适应画布">{Math.round(zoom*100)}%</button>
      <button onClick={()=>zoomIn()} aria-label="放大"><Plus size={14}/></button><i/>
      <button onClick={()=>fit()} aria-label="适应画布"><Maximize size={14}/></button>
    </div>
    {nodes.length>0&&<button className={'ofw-health'+(m.issue?' is-warning':'')} title={m.issue?.reason||'已连接全部步骤'}
      onClick={()=>{if(m.issue) {m.select(m.issue.id);m.focus()} else m.select(null)}}>
      {m.issue?<AlertCircle size={14}/>:<Check size={14}/>}<span>{m.issue?.reason||nodes.length+' 个步骤已连接'}</span>
      {m.issue&&<ArrowDown size={13}/>}
    </button>}
  </div>
}

export default function PipelineCanvas({model}:{model:PipelineModel}) {
  return <ReactFlowProvider><Stage model={model}/></ReactFlowProvider>
}
