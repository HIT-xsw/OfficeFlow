import {useEffect, useRef, useState} from 'react'
import {ChevronDown, Download, FileUp, Play, RotateCcw, Save} from 'lucide-react'
import FlowCanvas, {type Picked} from './FlowCanvas'
import Inspector from './Inspector'
import {
  compile, emptyBindings, includes, inspect, parseWorkflow, preset, titles, toggleStep,
  type Bindings, type Point, type Scene, type Step, type Workflow,
} from './workflow'
import './flow.css'

type Props = {onRun:(scene:Scene, options:Record<string,unknown>)=>void}
type Draft = {
  flow:Workflow
  bindings:Bindings
  back:Workflow[]
  forward:Workflow[]
  saved:string|null
  picked:Picked
}
const storageKey=(scene:Scene)=>'officeflow.workflow.v1.'+scene
const primaryStep=(flow:Workflow)=>includes(flow,'branch')?'branch':includes(flow,'action')?'action':null
function read(scene:Scene):Draft {
  let flow = preset(scene)
  let saved:string|null = null
  try {
    const raw=localStorage.getItem(storageKey(scene))
    if(raw) {
      const value=parseWorkflow(raw)
      if(value.scene===scene){ flow=value; saved=JSON.stringify(flow) }
    }
  } catch { /* Invalid local data must never be executed. Start with the built-in. */ }
  return {flow,bindings:emptyBindings,back:[],forward:[],saved,picked:primaryStep(flow)}
}
const append=(history:Workflow[],flow:Workflow)=>[...history.slice(-39),flow]
const exportJSON=(flow:Workflow)=>{
  const portable = parseWorkflow(JSON.stringify(flow))
  const blob = new Blob([JSON.stringify(portable,null,2)],{type:'application/json'})
  const url=URL.createObjectURL(blob)
  const anchor=document.createElement('a')
  anchor.download=titles[flow.scene]+'.officeflow.json'
  anchor.href=url
  document.body.appendChild(anchor)
  anchor.click()
  anchor.remove()
  window.setTimeout(()=>URL.revokeObjectURL(url),30000)
}

export default function FlowEditor({onRun}:Props) {
  const [scene,setScene]=useState<Scene>('notice')
  const [store,setStore]=useState<Record<Scene,Draft>>(()=>({
    notice:read('notice'), archive:read('archive'), monthly:read('monthly'),
  }))
  const [fitToken,setFitToken]=useState(0)
  const [message,notify]=useState('')
  const fileInput=useRef<HTMLInputElement>(null)
  const {flow,bindings,picked,back,forward,saved}=store[scene]
  const issue=inspect(flow,bindings)
  const dirty=JSON.stringify(flow)!==(saved??JSON.stringify(preset(scene)))
  useEffect(()=>{
    if(!message) return
    const timer=setTimeout(()=>notify(''),3700)
    return ()=>clearTimeout(timer)
  },[message])
  const update=(values:Partial<Draft>,target=scene)=>setStore(prev=>({
    ...prev,[target]:{...prev[target],...values},
  }))
  const pick=(key:Picked)=>update({picked:key})
  const change=(next:Workflow,selected:Picked=picked)=>{
    if (JSON.stringify(next)===JSON.stringify(flow)) return
    update({flow:next,back:append(back,flow),forward:[],picked:selected})
  }
  function navigate(direction:'undo'|'redo') {
    const undo=direction==='undo'
    const next=(undo?back:forward).at(-1)
    if (!next) return
    update({
      flow:next,back:undo?back.slice(0,-1):append(back,flow),
      forward:undo?append(forward,flow):forward.slice(0,-1),
      picked:typeof picked==='string' && includes(next,picked)?picked:primaryStep(next),
    })
  }
  function replace(next:Workflow) {
    const previous=store[next.scene]
    update({flow:next,picked:primaryStep(next),bindings:emptyBindings,
      back:append(previous.back,previous.flow),forward:[]},next.scene)
    setScene(next.scene)
    setFitToken(t=>t+1)
  }
  function add(id:Step,position?:Point) {
    if (includes(flow,id)) return
    change(toggleStep(flow,id,position),id)
    setFitToken(t=>t+1)
  }
  function remove() {
    if (!picked) return
    if (Array.isArray(picked)) {
      change({...flow,links:flow.links.filter(([a,b])=>a!==picked[0] || b!==picked[1])},null)
    } else {
      change(toggleStep(flow,picked),null)
      setFitToken(t=>t+1)
      if (picked==='branch'||picked==='skip') notify('已移除筛选。所有数据行都将进入处理步骤。')
    }
  }
  function save() {
    try {
      const raw=JSON.stringify(parseWorkflow(JSON.stringify(flow)))
      localStorage.setItem(storageKey(scene),raw)
      update({saved:raw})
      notify('已保存到本机。手填列名和比较值不会保存。')
    } catch { notify('无法保存到本机。请检查可用空间，或导出 JSON 文件。') }
  }
  function run() {
    if (issue) { pick(includes(flow,issue.step)?issue.step:null); notify(issue.reason); return }
    try { onRun(scene,compile(flow,bindings)) }
    catch (error) { notify(error instanceof Error?error.message:'无法打开运行配置。') }
  }
  async function load(file:File) {
    try {
      if (file.size>32768) throw new Error('模板超过 32 KB。请导入工作流 JSON 文件。')
      const next=parseWorkflow(await file.text())
      replace(next)
      notify('已载入「'+titles[next.scene]+'」。保存后才会更新本机模板。')
    } catch(error) {notify(error instanceof Error?error.message:'无法读取文件。请检查格式。')}
  }
  const reset=()=>{ replace(preset(scene));notify('已恢复内置模板，可撤销。') }
  return <section className="of-flow" aria-label="工作流编辑器" onKeyDown={e=>{
    if (e.target instanceof HTMLElement && e.target.closest('select,input,textarea,[contenteditable=true]')) return
    const key=e.key.toLowerCase()
    if (e.metaKey||e.ctrlKey) {
      if(key==='s'){ e.preventDefault(); save() }
      else if(key==='z'){ e.preventDefault(); navigate(e.shiftKey?'redo':'undo') }
      else if(key==='y'){ e.preventDefault(); navigate('redo') }
    } else if(key==='delete' || key==='backspace'){
      if(e.target instanceof HTMLElement && e.target.closest('.ofw-canvas')) {e.preventDefault();remove()}
    }
  }}>
    <div className="ofw-bar">
      <div className="ofw-picker">
        <strong>{titles[scene]}</strong><ChevronDown size={16}/>
        <select value={scene} aria-label="切换工作流" onChange={e=>{
          setScene(e.target.value as Scene)
          setFitToken(t=>t+1)
          notify('')
        }}>
          {Object.entries(titles).map(([k,name])=><option key={k} value={k}>{name}</option>)}
        </select>
      </div>
      <span className="ofw-origin">{dirty?'未保存':saved?'已保存':'内置模板'}</span>
      <button title="恢复当前场景的内置模板" aria-label="恢复内置模板" onClick={reset}><RotateCcw size={15}/></button>
      <div className="ofw-actions">
        <input type="file" hidden ref={fileInput} accept=".json,application/json" onChange={e=>{
          const file=e.target.files?.[0]
          e.target.value=''
          if(file) void load(file)
        }}/>
        <button title="导入离线 JSON 模板" aria-label="导入" onClick={()=>fileInput.current?.click()}><FileUp size={16}/><span>导入</span></button>
        <button title="导出离线 JSON 模板，仅含画布和预设选项" aria-label="导出" onClick={()=>{
          try {exportJSON(flow);notify('已请求导出模板，仅包含步骤、布局与预设选项。')}
          catch { notify('无法导出模板，请检查配置和下载权限。') }
        }}><Download size={16}/><span>导出</span></button>
        <button title="保存当前场景到本机 (Ctrl+S)" aria-label="保存" className="ofw-save" onClick={save}><Save size={16}/><span>保存</span></button>
        <button className="ofw-run" onClick={run} aria-disabled={!!issue} title={issue?.reason||'下一步选择文件和输出位置'}>
          <Play size={14} fill="currentColor"/>配置运行
        </button>
      </div>
    </div>
    <div className="ofw-workspace">
      <FlowCanvas key={scene} {...{flow,picked,pick,change,add,issue,notify,fitToken}}
        undo={back.length?()=>navigate('undo'):undefined}
        redo={forward.length?()=>navigate('redo'):undefined}/>
      <Inspector {...{flow,picked,pick,change,add,issue,bindings,remove,reset}} bind={next=>update({bindings:next})}/>
    </div>
    {message && <div className="ofw-toast" role="status">{message}</div>}
  </section>
}
