import {catalog} from '../catalog'
import {accepts, fieldsFor, initialOptions, rowActions} from './fields'
import {canIterate, firstOnly, MAX_ITERATIONS, MAX_STEPS, outputsFor} from './ports'
import {columns, needsValue, operators, type Point} from './workflow'

export type RuntimeStep = {action:string; options:Record<string,any>}
export type Runtime = Record<string, Record<string,string>>
export type Filter = 'extension'|'nameContains'|'nameExcludes'
export type Operation = {
  id:string; action:string; version:1; options:Record<string,string>
  filter?:{kind:Filter; extension?:string}
  each?:number
  row?:{column:typeof columns[number]; op:keyof typeof operators}
}
export type Chain = {
  format:'officeflow.pipeline'; version:1; nodes:Operation[]; links:[string,string][]
  layout:Record<string,Point>
}
export const emptyChain = ():Chain => ({format:'officeflow.pipeline',version:1,nodes:[],links:[],layout:{}})
export const tools = new Map(catalog.map(t=>[t.id,t]))
export const extensions = [...new Set([...catalog.flatMap(t=>t.ext), 'zip','txt','xml','csv','webp','tif','gif','md','json'])].sort()
export const describeTypes = (types:string[]) => types.length ? types.map(t=>t==='*'?'任意':t.toUpperCase()).join(' / ') : '仅核对'
export const inputTypes = (action:string) => {
  const list=tools.get(action)?.ext
  return list?.length ? list : ['*']
}
export const newOperation = (action:string,id:string):Operation =>
  ({id,action,version:1,options:initialOptions(action)})
export const point = (index:number) => ({x:0,y:index*146})
export type Issue = {id:string; reason:string}
const isPlain = (obj:unknown):obj is Record<string,any> =>
  !!obj && typeof obj==='object' && Object.getPrototypeOf(obj)===Object.prototype
const shape = (obj:unknown, keys:string[]) => isPlain(obj) && Object.keys(obj).every(k=>keys.includes(k))
const validNumber = (x:unknown) => typeof x==='number' && Number.isFinite(x) && Math.abs(x)<=20000
function check(test:unknown, reason='工作流结构有误或含有不允许的字段。'):asserts test {
  if (!test) throw new Error(reason)
}

// A saved draft can have loose ends. A loop edge is never legal: iteration is
// explicit, bounded and delegated to the executor via flowEach.
export function parseChain(raw:unknown):Chain {
  check(isPlain(raw) && shape(raw,['format','version','nodes','links','layout']))
  check(raw.format==='officeflow.pipeline' && raw.version===1,'请使用支持的工作流版本。')
  check(Array.isArray(raw.nodes) && raw.nodes.length<=MAX_STEPS && Array.isArray(raw.links) &&
    raw.links.length<=MAX_STEPS-1 && isPlain(raw.layout),'步骤或连线超过限制。')
  const ids=new Set<string>()
  for (const n of raw.nodes) {
    check(shape(n,['id','action','version','options','filter','each','row']) && n.version===1)
    check(typeof n.id==='string' && /^n[0-9a-z]{1,16}$/.test(n.id) && !ids.has(n.id),'步骤编号重复或不合法。')
    ids.add(n.id)
    check(tools.has(n.action),'当前版本尚不支持模板中的某个工具，请先更新应用。')
    const p=raw.layout[n.id]
    check(shape(p,['x','y']) && validNumber(p.x) && validNumber(p.y),'画布坐标无效。')
    const fields=fieldsFor(n.action).filter(f=>f.kind!=='text')
    check(shape(n.options,fields.map(f=>f.key)) && fields.every(f=>accepts(f,n.options[f.key])),
      '「'+tools.get(n.action)!.title+'」含非法参数或缺少设置。')
    if (n.filter!==undefined) {
      const f=n.filter
      check(isPlain(f) && (f.kind==='extension'
        ? shape(f,['kind','extension']) && extensions.includes(f.extension)
        : shape(f,['kind']) && ['nameContains','nameExcludes'].includes(f.kind)), '文件条件无效。')
    }
    if (n.each!==undefined) check(canIterate(n.action) && Number.isInteger(n.each) && n.each>=1 &&
      n.each<=MAX_ITERATIONS,'循环次数超出限制，或此工具须整批处理。')
    if (n.row!==undefined) {
      check(rowActions.has(n.action) && shape(n.row,['op','column']) && columns.includes(n.row.column) &&
        typeof n.row.op==='string' && Object.hasOwn(operators,n.row.op),'名单筛选条件无效。')
    }
  }
  check(Object.keys(raw.layout).length===ids.size)
  const next=new Map<string,string>(), targets=new Set<string>()
  for (const edge of raw.links) {
    check(Array.isArray(edge) && edge.length===2 && edge.every(id=>ids.has(id)) && edge[0]!==edge[1],'连线端点无效。')
    const [a,b]=edge
    check(!next.has(a) && !targets.has(b),'每个步骤只可连接一个前置和一个后续步骤。')
    next.set(a,b)
    targets.add(b)
  }
  for (const id of ids) {
    let current=id
    const seen=new Set<string>()
    while (next.has(current)) {
      check(!seen.has(current),'不允许环形连线，请使用「逐个文件处理」。')
      seen.add(current)
      current=next.get(current)!
    }
  }
  return raw as Chain
}

export function components(flow:Chain):Operation[][] {
  const next=new Map(flow.links)
  const incoming=new Set(next.values())
  const nodes=new Map(flow.nodes.map(n=>[n.id,n]))
  return flow.nodes.filter(n=>!incoming.has(n.id)).map(start=>{
    const path:Operation[]=[]
    for (let n:Operation|undefined=start; n && path.length<flow.nodes.length; n=nodes.get(next.get(n.id)!)) path.push(n)
    return path
  })
}

export const typeAfter = (n:Operation, source:string[]) => {
  let incoming = source
  if (n.filter?.kind==='extension') incoming=[n.filter.extension!]
  if (incoming.includes('*')) incoming=inputTypes(n.action)
  if (n.action==='officeUpgrade') return incoming.map(ext=>ext+'x')
  if (n.action==='recipientMark') return [...new Set(incoming.map(ext=>ext==='pdf'?'pdf':'png'))]
  const out=outputsFor(n.action,n.options)
  return out.includes('*') ? incoming : out
}

// Test extensions on every connected stretch, including disconnected drafts.
// This is also used during a manual connect before committing the new edge.
export function portIssue(flow:Chain):Issue|undefined {
  for (const part of components(flow)) {
    let prev:string[]=['*']
    for (const [i,n] of part.entries()) {
      const title=tools.get(n.action)!.title
      if (i && firstOnly(n.action)) return {id:n.id,reason:'「'+title+'」需单独选择配套材料，只能放在第一步。'}
      if (!prev.length) return {id:n.id,reason:'前一步只显示核对结果，没有可传入的文件。'}
      const incoming=inputTypes(n.action)
      const ext=n.filter?.extension
      if (ext && !prev.includes('*') && !prev.includes(ext))
        return {id:n.id,reason:'上一步不会生成 '+ext.toUpperCase()+' 文件，请修改条件。'}
      const candidates=ext?[ext]:prev
      if (!incoming.includes('*') && !candidates.includes('*') && candidates.some(t=>!incoming.includes(t))) {
        const some = candidates.some(t=>incoming.includes(t))
        return {id:n.id,reason:'「'+title+'」接收 '+describeTypes(incoming)+'。'+
          (some?'请加扩展名条件筛选。':'上一步输出 '+describeTypes(candidates)+'。')}
      }
      prev=typeAfter(n,prev)
    }
  }
}

export function validate(flow:Chain, runtime?:Runtime):Issue|undefined {
  if (!flow.nodes.length) return {id:'',reason:'请先添加一个工具。'}
  const parts=components(flow)
  if (parts.length>1) return {id:parts[1][0].id,reason:'有步骤尚未连通，请连接输出和输入端口。'}
  const port=portIssue(flow)
  if (port) return port
  for (const n of flow.nodes) {
    if (n.each!==undefined && (!Number.isInteger(n.each)||n.each<1||n.each>MAX_ITERATIONS))
      return {id:n.id,reason:'逐个处理上限应为 1 至 '+MAX_ITERATIONS+'。'}
    const local=runtime?.[n.id]??{}
    for (const f of fieldsFor(n.action)) {
      if (f.kind==='text' && !runtime) continue
      if (!accepts(f, f.kind==='text' ? local[f.key]??f.initial : n.options[f.key]))
        return {id:n.id,reason:'请检查「'+f.title+'」'+(f.kind==='number'?'，范围 '+f.min+' 至 '+f.max:'。')}
    }
    if (n.action==='photo' && +n.options.maxKB<+n.options.minKB)
      return {id:n.id,reason:'最大体积不能小于最小体积。'}
    if (!runtime) continue
    if (n.filter && n.filter.kind!=='extension' && !local.fileKeyword?.trim())
      return {id:n.id,reason:'请填写文件名关键词。'}
    if (n.row?.column==='自定义列' && !local.rowColumn?.trim()) return {id:n.id,reason:'请填写判断列名。'}
    if (n.row && needsValue(n.row.op) && !local.rowValue?.trim()) return {id:n.id,reason:'请填写比较值。'}
  }
}

export function connect(flow:Chain, from:string, to:string):Chain {
  const result=parseChain({...flow,links:[...flow.links,[from,to]]})
  const issue=portIssue(result)
  if (issue) throw new Error(issue.reason)
  return result
}

export function compileChain(flow:Chain,runtime:Runtime):RuntimeStep[] {
  parseChain(flow)
  const issue=validate(flow,runtime)
  if (issue) throw new Error(issue.reason)
  return components(flow)[0].map(n=>{
    const options:Record<string,any>={}
    const local=runtime[n.id]??{}
    for (const f of fieldsFor(n.action)) {
      const v=f.kind==='text' ? local[f.key]??f.initial : n.options[f.key]
      if (f.kind==='flag') options[f.key]=v==='true'
      else if (n.action==='archive' && f.key==='required') options.required=v.split('+')
      else if (v!=='' || ['replacement','pages','purpose'].includes(f.key)) options[f.key]=v
    }
    if (n.filter) options.flowFilter={kind:n.filter.kind,value:n.filter.extension??local.fileKeyword.trim()}
    if (n.each) options.flowEach={limit:n.each}
    if (n.row) options.rowFilter={column:n.row.column==='自定义列'?local.rowColumn.trim():n.row.column,
      op:n.row.op,value:needsValue(n.row.op)?local.rowValue.trim():''}
    return {action:n.action,options}
  })
}
