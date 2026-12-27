import {useEffect, useRef, useState} from 'react'
import {BookOpen, ChevronDown, Download, FileUp, Package, Play, Plus, RotateCcw, Save} from 'lucide-react'
import FlowCanvas, {type Picked} from './FlowCanvas'
import Inspector from './Inspector'
import {
  compile, emptyBindings, includes, inspect, parseWorkflow, preset, titles, toggleStep,
  type Bindings, type Point, type Scene, type Step, type Workflow,
} from './workflow'
import PipelineCanvas from './PipelineCanvas'
import PipelineInspector from './PipelineInspector'
import {usePipeline} from './usePipeline'
import {buildPackage, gallery, importRecipe, readRecipe, type Recipe} from './flowPack'
import type {RuntimeStep} from './pipeline'
import Gallery from './Gallery'
import './flow.css'
import './pipeline.css'

type Props = {onRun:(scene:Scene, options:Record<string,unknown>)=>void; onPipeline?:(steps:RuntimeStep[])=>void}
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
async function download(flow:Recipe,asZip:boolean) {
  const portable=readRecipe(JSON.stringify(flow))
  const blob=asZip?new Blob([new Uint8Array(await buildPackage(portable))],{type:'application/zip'}):
    new Blob([JSON.stringify(portable,null,2)],{type:'application/json'})
  const url=URL.createObjectURL(blob)
  const anchor=document.createElement('a')
  anchor.download=(flow.format==='officeflow'?titles[flow.scene]:'多步流程')+'.officeflow.'+(asZip?'zip':'json')
  anchor.href=url
  document.body.appendChild(anchor)
  anchor.click()
  anchor.remove()
  window.setTimeout(()=>URL.revokeObjectURL(url),30000)
}

export default function FlowEditor({onRun,onPipeline}:Props) {
  const [scene,setScene]=useState<Scene>('notice')
  const [store,setStore]=useState<Record<Scene,Draft>>(()=>({
    notice:read('notice'), archive:read('archive'), monthly:read('monthly'),
  }))
  const [fitToken,setFitToken]=useState(0)
  const [message,notify]=useState('')
  const [custom,showCustom]=useState(false)
  const [library,openLibrary]=useState(false)
  const pipeline=usePipeline(onPipeline,notify)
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
  function accept(next:Recipe,name='导入的流程') {
    if(next.format==='officeflow.pipeline') {
      pipeline.replace(next,name)
      showCustom(true)
    } else {
      replace(next)
      showCustom(false)
    }
  }
  async function load(file:File) {
    try {
      const next=await importRecipe(file)
      accept(next)
      notify('已载入「'+(next.format==='officeflow'?titles[next.scene]:'多步流程')+'」。保存后才会更新本机模板。')
    } catch(error) {notify(error instanceof Error?error.message:'无法读取文件。请检查格式。')}
  }
  async function share(asZip:boolean) {
    try {
      await download(custom?pipeline.draft.flow:flow,asZip)
      notify('已请求导出'+(asZip?'离线模板包':' JSON')+'，不含文件、路径和手填文字。')
    } catch(error) {notify(error instanceof Error?error.message:'无法导出模板，请检查配置。')}
  }
  const choose=(key:string)=>{
    if (key==='custom'||key.startsWith('p-')) {
      if(key!=='custom') pipeline.switchTo(key.slice(2))
      showCustom(true)
    } else {
      setScene(key as Scene)
      setFitToken(t=>t+1)
      showCustom(false)
    }
  }
  const currentIssue=custom?pipeline.issue:issue
  const saveActive=()=>custom?pipeline.save():save()
  const history=custom?pipeline.navigate:navigate
  const reset=()=>{ replace(preset(scene));notify('已恢复内置模板，可撤销。') }
  return <section className="of-flow" aria-label="工作流编辑器" onKeyDown={e=>{
    if(library) return
    if (e.target instanceof HTMLElement && e.target.closest('select,input,textarea,[contenteditable=true]')) return
    const key=e.key.toLowerCase()
    if (e.metaKey||e.ctrlKey) {
      if(key==='s'){ e.preventDefault(); saveActive() }
      else if(key==='z'){ e.preventDefault(); history(e.shiftKey?'redo':'undo') }
      else if(key==='y'){ e.preventDefault(); history('redo') }
    } else if(key==='delete' || key==='backspace'){
      if(e.target instanceof HTMLElement && e.target.closest('.ofw-canvas')) {e.preventDefault();custom?pipeline.remove():remove()}
    }
  }}>
    <div className="ofw-bar">
      <div className="ofw-picker">
        <strong>{custom?(pipeline.draft.name||'多步流程'):titles[scene]}</strong><ChevronDown size={16}/>
        <select value={custom?(pipeline.draft.key?'p-'+pipeline.draft.key:'custom'):scene}
          aria-label="切换工作流" onChange={e=>{notify('');choose(e.target.value)}}>
          {Object.entries(titles).map(([k,name])=><option key={k} value={k}>{name}</option>)}
          {!pipeline.draft.key&&<option value="custom">{pipeline.draft.name||'多步流程'}</option>}
          {pipeline.shelf.length>0&&<optgroup label="本机多步流程">
            {pipeline.shelf.map(v=><option key={v.key} value={'p-'+v.key}>{v.name}</option>)}
          </optgroup>}
        </select>
      </div>
      <span className="ofw-origin">{custom?(pipeline.dirty?'未保存':pipeline.saved?'已保存':'新流程'):
        dirty?'未保存':saved?'已保存':'内置模板'}</span>
      <button title={custom?'恢复上次保存的版本':'恢复当前场景的内置模板'} aria-label={custom?'恢复本机版本':'恢复内置模板'}
        onClick={custom?pipeline.reset:reset}><RotateCcw size={15}/></button>
      <button className="ofp-create" title="新建可组合任意工具的多步流程" aria-label="新建多步流程" onClick={()=>{
        pipeline.replace()
        showCustom(true)
        notify('')
      }}><Plus size={16}/>新建流程</button>
      <button title="浏览离线模板库" aria-label="模板库" onClick={()=>openLibrary(true)}><BookOpen size={16}/><span>模板库</span></button>
      <div className="ofw-actions">
        <input type="file" hidden ref={fileInput} accept=".json,.zip,application/json,application/zip" onChange={e=>{
          const file=e.target.files?.[0]
          e.target.value=''
          if(file) void load(file)
        }}/>
        <button title="导入 JSON 或 ZIP 离线模板包" aria-label="导入" onClick={()=>fileInput.current?.click()}><FileUp size={16}/><span>导入</span></button>
        <button title="导出 JSON 模板" aria-label="导出" onClick={()=>share(false)}><Download size={16}/><span>导出</span></button>
        <button title="导出离线模板包（ZIP）" aria-label="导出离线模板包" onClick={()=>share(true)}><Package size={16}/><span>打包</span></button>
        <button title="保存到本机 (Ctrl+S)" aria-label="保存" className="ofw-save" onClick={saveActive}><Save size={16}/><span>保存</span></button>
        <button className="ofw-run" onClick={custom?pipeline.run:run} aria-disabled={!!currentIssue} title={currentIssue?.reason||'下一步选择文件和输出位置'}>
          <Play size={14} fill="currentColor"/>配置运行
        </button>
      </div>
    </div>
    {custom?<div className="ofw-workspace">
      <PipelineCanvas model={pipeline}/>
      <PipelineInspector model={pipeline}/>
    </div>:<div className="ofw-workspace">
      <FlowCanvas key={scene} {...{flow,picked,pick,change,add,issue,notify,fitToken}}
        undo={back.length?()=>navigate('undo'):undefined}
        redo={forward.length?()=>navigate('redo'):undefined}/>
      <Inspector {...{flow,picked,pick,change,add,issue,bindings,remove,reset}} bind={next=>update({bindings:next})}/>
    </div>}
    {library&&<Gallery examples={gallery} close={()=>openLibrary(false)}
      choose={v=>{accept(v.make(),v.name);openLibrary(false);notify('已载入「'+v.name+'」。确认设置后再运行。')}}/>}
    {message && <div className="ofw-toast" role="status">{message}</div>}
  </section>
}
