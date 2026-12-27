import {useState} from 'react'
import {MAX_STEPS} from './ports'
import {compileChain, components, connect, emptyChain, newOperation, parseChain, point, tools, validate,
  type Chain, type Operation, type Runtime, type RuntimeStep} from './pipeline'
import type {Point} from './workflow'

export type Selection = string | [string,string] | null
type Saved = {key:string;name:string;flow:Chain}
type Draft = Saved & {runtime:Runtime;undo:Chain[];redo:Chain[];selection:Selection}
const key='officeflow.pipeline.v1'
const fresh = (v:Saved={key:'',name:'我的流程',flow:emptyChain()}):Draft =>
  ({...v,runtime:{},undo:[],redo:[],selection:v.flow.nodes[0]?.id??null})
const load = ():Saved[]=>{
  try {
    const raw=JSON.parse(localStorage.getItem(key)||'[]')
    if (!Array.isArray(raw)) return []
    return raw.slice(0,40).flatMap(r=>{
      try {
        if(typeof r.key!=='string'||!/^p[a-z0-9]{1,20}$/.test(r.key)||typeof r.name!=='string'||r.name.length>32) return []
        return [{key:r.key,name:r.name,flow:parseChain(r.flow)}]
      } catch {return []}
    })
  } catch {return []}
}
const track = (history:Chain[],flow:Chain)=>[...history.slice(-39),flow]
const bounded = (p:Point)=>({x:Math.max(-20000,Math.min(20000,Math.round(p.x))),y:Math.max(-20000,Math.min(20000,Math.round(p.y)))})
const uid=(prefix:string)=>prefix+crypto.randomUUID().replace(/-/g,'').slice(0,14)

export function usePipeline(send:((steps:RuntimeStep[])=>void)|undefined,notify:(text:string)=>void) {
  const [shelf,setShelf]=useState<Saved[]>(load)
  const [draft,set]=useState<Draft>(()=>fresh(shelf[0]))
  const [fit,setFit]=useState(0)
  const [removing,setRemoving]=useState(false)
  const {flow,runtime,selection,undo,redo}=draft
  const saved=shelf.find(v=>v.key===draft.key)
  const dirty=(!saved?flow.nodes.length>0:saved.name!==draft.name||JSON.stringify(flow)!==JSON.stringify(saved.flow))
  const issue=validate(flow,runtime)
  const change=(delta:Partial<Draft>)=>set(v=>({...v,...delta}))
  const select=(selection:Selection)=>change({selection})
  const focus=()=>setFit(i=>i+1)
  function edit(next:Chain,selection:Selection=draft.selection) {
    if (JSON.stringify(next)===JSON.stringify(flow)) return
    change({flow:next,undo:track(undo,flow),redo:[],selection})
  }
  function navigate(direction:'undo'|'redo') {
    const backwards=direction==='undo'
    const next=(backwards?undo:redo).at(-1)
    if (!next) return
    change({flow:next,selection:next.nodes.find(n=>n.id===selection)?.id??next.nodes[0]?.id??null,
      undo:backwards?undo.slice(0,-1):track(undo,flow),redo:backwards?track(redo,flow):redo.slice(0,-1)})
    focus()
  }
  function replace(next:Chain=emptyChain(),name='我的流程',id='') {
    const value=fresh({key:id,name,flow:next})
    // A replaced draft remains recoverable with Undo, but never acquires
    // authority to overwrite a different saved workflow.
    set({...value,undo:!id&&flow.nodes.length?[flow]:[]})
    setRemoving(false)
    focus()
  }
  function switchTo(id:string) {
    const value=shelf.find(v=>v.key===id)
    if(value && id!==draft.key) {
      if (dirty) {notify('当前流程尚未保存。请先保存，或用恢复按钮放弃修改。');return}
      replace(value.flow,value.name,id)
    }
  }
  function save(copy=false) {
    try {
      const latest=load()
      const id=copy||!draft.key?uid('p'):draft.key
      const name=(draft.name.trim()||'我的流程')+(copy?' 副本':'')
      const item={name:name.slice(0,32),key:id,flow:parseChain(JSON.parse(JSON.stringify(flow)))}
      const next=[item,...latest.filter(v=>v.key!==id)]
      if(next.length>40) throw new Error('本机可以保存 40 个流程，请先导出并删除不再使用的流程。')
      localStorage.setItem(key,JSON.stringify(next))
      setShelf(next)
      change({key:id,name:item.name})
      notify('已保存到本机。文件、路径和手填文字不会保存。')
    } catch(e) {notify(e instanceof Error?e.message:'无法保存，请检查参数和存储空间。')}
  }
  function removeSaved() {
    if (!removing) {setRemoving(true);return}
    try {
      const next=load().filter(v=>v.key!==draft.key)
      localStorage.setItem(key,JSON.stringify(next))
      setShelf(next)
      change({key:''})
      setRemoving(false)
      notify('已删除本机保存的流程。画布仍可编辑，任务文件未改变。')
    } catch {notify('无法更新本机流程列表。')}
  }
  function add(action:string,position?:Point) {
    if (!tools.has(action)) return
    if (flow.nodes.length>=MAX_STEPS) {notify('每个流程最多可添加 '+MAX_STEPS+' 个步骤。');return}
    const n=newOperation(action,uid('n'))
    const parts=components(flow)
    const last=(parts.find(path=>path.some(node=>node.id===selection))??parts.at(-1))?.at(-1)
    const prev=last&&flow.layout[last.id]
    const place=bounded(position??(prev?{x:prev.x,y:prev.y+point(1).y}:point(0)))
    let result={...flow,nodes:[...flow.nodes,n],layout:{...flow.layout,[n.id]:place}}
    if(last){
      try {result=connect(result,last.id,n.id)}
      catch(e) {notify((e as Error).message+' 已单独放置。')}
    }
    edit(result,n.id)
    if(!position||!last) focus()
  }
  function link(a:string,b:string) {
    try {edit(connect(flow,a,b),[a,b])}
    catch(e) {notify((e as Error).message)}
  }
  function remove() {
    if(!selection) return
    if(Array.isArray(selection)) {
      edit({...flow,links:flow.links.filter(([a,b])=>a!==selection[0]||b!==selection[1])},null)
    } else {
      const from=flow.links.find(([_,b])=>b===selection)?.[0]
      const to=flow.links.find(([a])=>a===selection)?.[1]
      const layout={...flow.layout}
      delete layout[selection]
      let result={...flow,nodes:flow.nodes.filter(n=>n.id!==selection),layout,
        links:flow.links.filter(pair=>!pair.includes(selection))}
      if(from && to) {
        try {result=connect(result,from,to)}
        catch {notify('相邻步骤的文件类型不匹配，请补充转换步骤。')}
      }
      edit(result,to??from??null)
    }
  }
  function arrange() {
    const layout:Chain['layout']={}
    for (const [col,part] of components(flow).entries()) {
      for (const [i,n] of part.entries()) layout[n.id]={...point(i),x:col*310}
    }
    edit({...flow,layout})
    focus()
  }
  function run() {
    if (!send) {notify('当前运行环境尚未接入多步执行。');return}
    if (issue) {select(issue.id);notify(issue.reason);return}
    try {send(compileChain(flow,runtime))}
    catch(e) {notify((e as Error).message)}
  }
  return {draft,shelf,saved,dirty,fit,issue,removing,removeSaved,setRemoving,select,save,replace,switchTo,run,navigate,
    add,remove,arrange,link,focus,reset:()=>replace(saved?.flow,saved?.name,saved?.key),
    rename:(name:string)=>change({name}),
    update:(id:string,patch:Partial<Operation>)=>edit({...flow,nodes:flow.nodes.map(n=>n.id===id?{...n,...patch}:n)}),
    bind:(id:string,k:string,value:string)=>change({runtime:{...runtime,[id]:{...runtime[id],[k]:value}}}),
    move:(id:string,p:Point)=>edit({...flow,layout:{...flow.layout,[id]:bounded(p)}})}
}
export type PipelineModel = ReturnType<typeof usePipeline>
