import {memo, useCallback, useEffect, useMemo, useRef, useState} from 'react'
import {
  Background, Handle, MarkerType, Position, ReactFlow, ReactFlowProvider,
  useReactFlow, useViewport, type Edge, type Node, type NodeProps,
} from '@xyflow/react'
import {
  CheckCircle2, CircleAlert, FileOutput, FileSpreadsheet, Files, FileText,
  FolderArchive, GitBranch, ListChecks, Maximize, Minus, Plus, Redo2,
  Repeat2, SkipForward, Sigma, Undo2, Waypoints, X,
} from 'lucide-react'
import {
  documents, engines, includes, label, NODE_H, NODE_W, operators, place, steps, vacantLinks,
  type Issue, type Link, type Point, type Scene, type Step, type Workflow,
} from './workflow'
import '@xyflow/react/dist/style.css'

export type Picked = Step | Link | null
export function StepIcon({scene,id}:{scene:Scene; id:Step}) {
  const Icon = {
    source:scene==='monthly'?Files:FileSpreadsheet,
    each:Repeat2, branch:GitBranch, skip:SkipForward,
    action:{notice:FileText, archive:ListChecks, monthly:Sigma}[scene],
    output:{notice:FileOutput, archive:FolderArchive, monthly:FileSpreadsheet}[scene],
  }[id]
  return <span className={'ofw-symbol ofw-'+id}><Icon size={19} strokeWidth={1.9}/></span>
}

function caption(flow:Workflow, id:Step) {
  const {settings:s,scene} = flow
  switch (id) {
    case 'source': return scene==='monthly' ? '多个报表文件' : 'Excel / CSV'
    case 'each': return '逐条处理记录'
    case 'branch': return s.column+' '+operators[s.op]
    case 'skip': return '不生成结果'
    case 'action': return scene==='archive' ? (s.required?.length ?? documents.length)+' 类必备材料'
      : scene==='monthly' ? '金额列 · '+s.amount : 'Word 模板'
    case 'output': return scene==='archive' ? '每人一份' : scene==='monthly' ? '核对表与汇总表'
      : s.docx ? 'PDF + DOCX' : engines[s.engine!]
  }
}
type StepNode = Node<{scene:Scene; step:Step; detail:string; issue:boolean}, 'block'>
const Card = memo(function Card({data, selected}: NodeProps<StepNode>) {
  const {scene, step:id, detail, issue} = data
  const incoming = id==='skip'?Position.Right:(id==='each'||id==='output')?Position.Left:Position.Top
  const outgoing = id==='each'||id==='branch'?Position.Bottom:Position.Right
  return <div className={'ofw-card'+(selected?' is-active':'')+(issue?' is-issue':'')} data-step={id}>
    {id !== 'source' && <Handle type="target" position={incoming} id="in" aria-label="输入端"/>}
    <StepIcon scene={scene} id={id}/>
    <div className="ofw-copy"><strong>{label(scene,id)}</strong><span title={detail}>{detail}</span></div>
    {issue && <CircleAlert className="ofw-dot" size={14}/>}
    {id !== 'output' && id !== 'skip' &&
      <Handle type="source" position={outgoing} id="next" aria-label={id==='branch'?'符合条件':'输出端'}/>}
    {id==='branch' && <Handle type="source" position={Position.Left} id="no" aria-label="不符合条件"/>}
  </div>
})
const nodeTypes = {block:Card}
const normalize = (position: Point) => ({
  x:Math.max(-10000,Math.min(10000,Math.round(position.x))),
  y:Math.max(-10000,Math.min(10000,Math.round(position.y))),
})
type CanvasProps = {
  flow:Workflow
  picked:Picked
  issue?:Issue
  pick:(value:Picked)=>void
  change:(next:Workflow)=>void
  add:(id:Step,p?:Point)=>void
  undo?:()=>void
  redo?:()=>void
  notify:(text:string)=>void
  fitToken:number
}
const edgeName = (from:Step,to:Step) => from+'-'+to
function Diagram({flow,picked,pick,change,issue,add,undo,redo,notify,fitToken}:CanvasProps) {
  const {fitView,zoomIn,zoomOut,screenToFlowPosition} = useReactFlow<StepNode, Edge>()
  const {zoom} = useViewport()
  const canvas = useRef<HTMLDivElement>(null)
  const [moving,setMoving] = useState<{id:string;position:Point}|null>(null)
  const [open,setOpen] = useState(false)
  const fit = useCallback((duration=160) => {
    void fitView({duration, padding:0.09, maxZoom:1.15})
  }, [fitView])
  useEffect(()=>{
    let frame = 0
    const schedule = () => {
      cancelAnimationFrame(frame)
      frame = requestAnimationFrame(()=>fit(0))
    }
    const observer = new ResizeObserver(schedule)
    if(canvas.current) observer.observe(canvas.current)
    schedule()
    return ()=>{cancelAnimationFrame(frame);observer.disconnect()}
  },[fit,fitToken])

  const nodes = useMemo<StepNode[]>(()=>flow.nodes.map(({id,x,y})=>({
    id,type:'block',width:NODE_W,height:NODE_H,
    data:{scene:flow.scene,step:id,detail:caption(flow,id),issue:issue?.step===id},
    position:moving?.id===id?moving.position:{x,y}, selected:picked===id,
    ariaLabel:label(flow.scene,id),
  })),[flow,moving,picked,issue?.step])
  const edges = useMemo<Edge[]>(()=>flow.links.map(([from,to])=>{
    const negative = to==='skip'
    const selected = Array.isArray(picked) && from===picked[0] && to===picked[1]
    const branch = from==='branch'
    const color = selected?'#06735a':negative?'#ae7941':branch?'#278569':'#7d9f93'
    return {
      id:edgeName(from,to),type:'smoothstep',source:from,target:to,
      sourceHandle:negative?'no':'next',targetHandle:'in',selected,
      label:branch?(negative?'否':'是'):undefined,
      labelStyle:{fill:negative?'#99602d':'#147c60',fontWeight:600,fontSize:12},
      labelBgStyle:{fill:negative?'#fbefdf':'#ddf3ea'},
      labelBgPadding:[6,3],labelBgBorderRadius:5,
      markerEnd:{type:MarkerType.ArrowClosed,color,width:16,height:16},
      style:{stroke:color,strokeWidth:selected?3:1.8,strokeDasharray:negative?'5 4':undefined},
      interactionWidth:22,ariaLabel:label(flow.scene,from)+' 至 '+label(flow.scene,to),
    }
  }),[flow,picked])
  const gaps = vacantLinks(flow)
  const focus = () => { setOpen(false); canvas.current?.focus({preventScroll:true}) }
  const missing = issue && !includes(flow,issue.step)
  return <div className="ofw-canvas" ref={canvas} tabIndex={-1} onKeyDown={event=>{
    if (event.key==='Escape') setOpen(false)
  }} onDragOver={event=>{
    if (event.dataTransfer.types.includes('application/x-officeflow-step')) {
      event.preventDefault(); event.stopPropagation(); event.dataTransfer.dropEffect='copy'
    }
  }} onDrop={event=>{
    const step = event.dataTransfer.getData('application/x-officeflow-step') as Step
    if (!steps.includes(step) || includes(flow,step)) return
    event.preventDefault(); event.stopPropagation()
    const point = screenToFlowPosition({x:event.clientX,y:event.clientY})
    add(step,normalize({x:point.x-NODE_W/2,y:point.y-NODE_H/2}))
    focus()
  }}>
    <div className="ofw-tools">
      <button className="ofw-add" aria-expanded={open} onClick={()=>setOpen(!open)}><Plus size={16}/>添加步骤</button>
      <i/>
      <button title="撤销" aria-label="撤销" disabled={!undo} onClick={undo}><Undo2 size={16}/></button>
      <button title="重做" aria-label="重做" disabled={!redo} onClick={redo}><Redo2 size={16}/></button>
      <button title="整理布局" aria-label="整理布局" onClick={()=>{
        change({...flow,nodes:flow.nodes.map(n=>place(n.id,includes(flow,'branch')))})
        requestAnimationFrame(()=>fit())
      }}><Waypoints size={16}/></button>
    </div>
    {open && <div className="ofw-library">
      <div><strong>流程步骤</strong><button aria-label="收起步骤" onClick={()=>setOpen(false)}><X size={15}/></button></div>
      {steps.filter(k=>k!=='skip').map(id=>{
        const present = includes(flow,id)
        return <button key={id} draggable={!present}
          onDragStart={ev=>{
            ev.dataTransfer.setData('application/x-officeflow-step',id)
            ev.dataTransfer.effectAllowed='copy'
          }}
          onClick={()=>{ if(present) pick(id); else add(id); focus() }}>
          <StepIcon scene={flow.scene} id={id}/>{label(flow.scene,id)}
          {present?<span>已添加</span>:<Plus size={14}/>}
        </button>
      })}
      <p>点击定位已有步骤，或拖入缺少的步骤。条件分支会同时添加跳过出口。</p>
    </div>}
    <div className="ofw-stage">
      <ReactFlow<StepNode,Edge> nodes={nodes} edges={edges} nodeTypes={nodeTypes}
        minZoom={0.25} maxZoom={2} deleteKeyCode={null} nodesFocusable edgesFocusable
        fitView fitViewOptions={{padding:0.09,maxZoom:1.15}} multiSelectionKeyCode={null}
        onPaneClick={()=>{pick(null);focus()}}
        onNodeClick={(_,n)=>{pick(n.data.step);focus()}}
        onNodeDragStart={(_,n)=>{pick(n.data.step);focus()}}
        onNodeDrag={(_,n)=>setMoving({id:n.id,position:n.position})}
        onNodeDragStop={(_,n)=>{
          setMoving(null)
          change({...flow,nodes:flow.nodes.map(old=>old.id===n.id?{...old,...normalize(n.position)}:old)})
        }}
        onEdgeClick={(_,edge)=>{pick([edge.source as Step, edge.target as Step]);focus()}}
        onConnect={connection=>{
          const pair = gaps.find(([a,b])=>a===connection.source && b===connection.target &&
            connection.sourceHandle===(b==='skip'?'no':'next'))
          if(!pair) {
            notify(gaps.length ? '端口不匹配。可连线 '+label(flow.scene,gaps[0][0])+' → '+label(flow.scene,gaps[0][1]) : '已有完整连线，不能重复连接或回连。')
            return
          }
          change({...flow,links:[...flow.links,pair]})
          pick(pair);focus()
        }}>
        <Background color="#cdd9d4" gap={20} size={1.2}/>
      </ReactFlow>
    </div>
    <div className="ofw-scale">
      <button aria-label="缩小" title="缩小" onClick={()=>void zoomOut({duration:120})}><Minus size={15}/></button>
      <button title="适应画布" onClick={()=>fit()}>{Math.round(zoom*100)}%</button>
      <button aria-label="放大" title="放大" onClick={()=>void zoomIn({duration:120})}><Plus size={15}/></button>
      <i/><button aria-label="适应画布" title="适应画布" onClick={()=>fit()}><Maximize size={14}/></button>
    </div>
    <button className={'ofw-health'+(issue?' is-warning':'')} title={issue?.reason||'节点与连线检查通过，运行时选择输入文件'}
      onClick={()=>{
        if (missing) { setOpen(true); return }
        if (issue) {pick(issue.step);focus()}
        fit()
      }}>
      {issue?<CircleAlert size={15}/>:<CheckCircle2 size={15}/>}
      <span>{issue?.reason || flow.nodes.length+' 个步骤 · 结构有效'}</span>
    </button>
  </div>
}
export default function FlowCanvas(props:CanvasProps) {
  return <ReactFlowProvider><Diagram {...props}/></ReactFlowProvider>
}
