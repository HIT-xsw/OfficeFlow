import {zipSync} from 'fflate'
import {compile, inspect, parseWorkflow, preset, titles, type Scene, type Workflow} from './workflow'
import {components, emptyChain, inputTypes, newOperation, parseChain, point, tools, typeAfter, validate, type Chain} from './pipeline'
import {outputsFor} from './ports'

export type Recipe = Workflow | Chain
export const MAX_PACKAGE=256*1024
export const MINIMUM_APP='1.0.0-rc.1'
const encoder=new TextEncoder()
const decoder=new TextDecoder('utf-8',{fatal:true})
const json=(value:unknown)=>encoder.encode(JSON.stringify(value,null,2)+'\n')
const demoBindings={column:'演示列',value:'演示值',amount:'演示列'}
const expected: Record<Scene,string> = {
  archive:'张华 001 生成归档包。017 缺照片，026 申请表重复。',
  monthly:'冲突编号 0008 的两笔待核对，草稿净额 1,280.50 元。',
  notice:'林知夏、陈鸣各生成一份 PDF，方圆缺报到地点。'
}
export type Example={id:string; name:string;group:string;input:string;output:string;steps:string[];make:()=>Recipe}
const exampleInput={notice:'一份含姓名和报到地点的名单',archive:'报名名单及按编号命名的附件',monthly:'两份月报，包含退款和重复单据'}
function sampleChain(actions:string[]):Chain {
  const flow=emptyChain()
  for (const [i,a] of actions.entries()) {
    const n=newOperation(a,'n'+(i+1))
    flow.nodes.push(n)
    flow.layout[n.id]=point(i)
    if(i) flow.links.push([flow.nodes[i-1].id,n.id])
  }
  return flow
}
export const gallery:Example[]=[
  ...Object.keys(titles).map(id=>{
    const scene=id as Scene
    return {id,name:titles[scene],group:'办公场景',input:exampleInput[scene],output:expected[scene],
      steps:['载入示例','逐行处理','查看待核对项'],make:()=>preset(scene)}
  }),
  ...([
    ['scan-packet','扫描件装订','图片','多张 JPG 或 PNG 照片','按文件顺序合成一份 PDF 并加水印。',['resize','imagesPdf','pdfWatermark']],
    ['document-bundle','文档转 PDF 合订','文档','多份 Word、Excel 或 PPT 文件','转换后按顺序合并为一份 PDF。',['officePdf','pdfMerge']],
    ['page-images','逐页图片打包','PDF','一份或多份 PDF','将页面转成 PNG 图片并压成一个 ZIP。',['pdfImages','zip']],
  ] as [string,string,string,string,string,string[]][]).map(([id,name,group,input,output,actions])=>({
    id,name,group,input,output,steps:actions.map(a=>tools.get(a)!.title),make:()=>sampleChain(actions)
  }))
]

function assert(ok:unknown, reason='模板包校验失败，请重新下载或从纸舟导出。'):asserts ok {
  if (!ok) throw new Error(reason)
}
export function readRecipe(text:string):Recipe {
  assert(encoder.encode(text).byteLength<=32768,'JSON 模板不得超过 32 KB。')
  let value
  try { value=JSON.parse(text.replace(/^\uFEFF/,'')) }
  catch { throw new Error('无法解析 JSON，请检查文件是否完整。') }
  return value?.format==='officeflow.pipeline' ? parseChain(value) : parseWorkflow(text)
}
export function checkRecipe(recipe:Recipe) {
  const problem=recipe.format==='officeflow' ? inspect(recipe,demoBindings) : validate(recipe)
  assert(!problem,problem?.reason)
}
export async function sha256(bytes:Uint8Array) {
  const digest=await crypto.subtle.digest('SHA-256',new Uint8Array(bytes))
  return Array.from(new Uint8Array(digest),n=>n.toString(16).padStart(2,'0')).join('')
}

// Each entry is explicitly enumerated. No user files, addresses, online links
// or free-form strings are taken from the editor. No extraction to disk.
export async function buildPackage(source:Recipe,samples:string[]=[]):Promise<Uint8Array> {
  const recipe=readRecipe(JSON.stringify(source))
  checkRecipe(recipe)
  const scene=recipe.format==='officeflow'
  const units=scene ? [{action:recipe.scene,options:compile(recipe,demoBindings)}] : components(recipe)[0]
  const outputs=scene ? outputsFor(recipe.scene,units[0].options)
    : components(recipe)[0].reduce<string[]>((types,n)=>typeAfter(n,types),['*'])
  const workflow=scene ? {...recipe,nodes:recipe.nodes.map(n=>n.id)} :
    {format:recipe.format,version:recipe.version,nodes:recipe.nodes,links:recipe.links}
  const layout=scene ? Object.fromEntries(recipe.nodes.map(({id,x,y})=>[id,{x,y}])) : recipe.layout
  const entries:Record<string,Uint8Array>={'workflow.json':json(workflow),'layout.json':json(layout)}
  if (samples.length) {
    assert(scene && samples.length<=2 && JSON.stringify(recipe)===JSON.stringify(preset(recipe.scene)),
      '只有原始演示模板可以携带内置虚构样本。')
    for (const [i,sample] of samples.entries()) {
      assert(validSample(sample),'样本含无效内容。')
      entries['samples/input'+(i+1)+'.csv']=encoder.encode(sample)
    }
    entries['samples/expected.json']=json({example:recipe.scene,expect:expected[recipe.scene]})
  }
  const files=await Promise.all(Object.entries(entries).map(async ([name,data])=>{
    assert(data.length<=32768,'包内单个条目不能超过 32 KB。')
    return {name,size:data.length,sha256:await sha256(data)}
  }))
  const manifest={
    format:'officeflow.bundle',version:1,templateId:(scene?recipe.scene:'pipeline')+'-'+files[0].sha256.slice(0,12),
    minimumApp:MINIMUM_APP, permissions:['read-picked-files','write-picked-folder'],
    tools:units.map(n=>({action:n.action,version:1})),
    components:[...new Set(units.map(n=>n.options.engine??n.options.language).filter(Boolean))],
    input:inputTypes(units[0].action),output:outputs,
    source:samples.length?'OfficeFlow synthetic examples':'local',files,
  }
  // ZIP Store and a fixed local timestamp keep archives byte-reproducible.
  const archive=zipSync({'manifest.json':json(manifest),...entries},{level:0,mtime:new Date(2020,0,1,12)})
  assert(archive.length<=MAX_PACKAGE)
  return archive
}
function validSample(sample:string) {
  return sample.length>0 && sample.length<16384 && !/[\u0000-\u0008\u000b-\u001f]/.test(sample) &&
    !/[\\/:<>="]/.test(sample) &&
    sample.split(/[\n,]/).every(v=>!(/^\s*[+@=-]/.test(v) && !/^-\d+(?:\.\d+)?$/.test(v)))
}
function readEntries(bytes:Uint8Array) {
  assert(bytes.length<=MAX_PACKAGE && bytes.length>30,'请选择小于 256 KB 的纸舟模板包。')
  const view=new DataView(bytes.buffer,bytes.byteOffset,bytes.byteLength)
  const out=new Map<string,string>()
  const allowed=/^(manifest\.json|workflow\.json|layout\.json|samples\/(?:input[12]\.csv|expected\.json))$/
  let cursor=0
  while (cursor+30<=bytes.length && view.getUint32(cursor,true)===0x04034b50) {
    assert(out.size<6,'文件数量超过限制。')
    const size=view.getUint32(cursor+18,true),length=view.getUint16(cursor+26,true)
    assert(view.getUint16(cursor+8,true)===0 && view.getUint16(cursor+6,true)===0 &&
      view.getUint16(cursor+28,true)===0 && size===view.getUint32(cursor+22,true) &&
      size<=32768 && length<=32,'仅支持纸舟导出的未压缩 ZIP，不支持加密或重新压缩的文件。')
    cursor+=30
    assert(cursor+length+size<=bytes.length)
    const name=decoder.decode(bytes.subarray(cursor,cursor+length))
    assert(allowed.test(name) && !out.has(name),'包中含有不支持的文件名、路径或重复条目。')
    cursor+=length
    out.set(name,decoder.decode(bytes.subarray(cursor,cursor+size)))
    cursor+=size
  }
  assert(out.has('manifest.json') && out.has('workflow.json') && out.has('layout.json'))
  return out
}
export async function openPackage(bytes:Uint8Array):Promise<Recipe> {
  const files=readEntries(bytes)
  const manifest=JSON.parse(files.get('manifest.json')!)
  assert(manifest?.minimumApp===MINIMUM_APP,'当前版本不支持此模板包声明的应用版本。')
  const workflow=JSON.parse(files.get('workflow.json')!)
  const layout=JSON.parse(files.get('layout.json')!)
  assert(Array.isArray(workflow?.nodes) && workflow.nodes.length<=24)
  const recipe=readRecipe(JSON.stringify(workflow.format==='officeflow'
    ? {...workflow,nodes:workflow.nodes.map((id:string)=>({id,...layout[id]}))}
    : {...workflow,layout}))
  const samples=Array.from(files).filter(([name])=>name.endsWith('.csv')).map(([,sample])=>sample)
  // Rebuild and compare the *whole* canonical package, including manifest,
  // CRCs, central directory and offsets, so appended entries cannot be hidden.
  const clean=await buildPackage(recipe,samples)
  assert(bytes.length===clean.length && bytes.every((b,i)=>b===clean[i]))
  return recipe
}

export async function importRecipe(file:File):Promise<Recipe> {
  assert(file.size<=MAX_PACKAGE,'模板包超过 256 KB。')
  const bytes=new Uint8Array(await file.arrayBuffer())
  if (/\.zip$/i.test(file.name)) return openPackage(bytes)
  assert(/\.json$/i.test(file.name),'请选择纸舟模板 ZIP 或 JSON。')
  return readRecipe(decoder.decode(bytes))
}
