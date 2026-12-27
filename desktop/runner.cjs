'use strict'
const fs=require('node:fs')
const path=require('node:path')
const {createHash,randomUUID}=require('node:crypto')
const {tools,maxSteps,maxIterations}=require('./tools.json')
const ext=file=>path.extname(file).slice(1).toLowerCase()
const assert=(ok,msg)=>{if(!ok)throw Error(msg)}
const accepts=(t,kind)=>!t.input.length||t.input.includes(kind)
const plan=req=>[{action:req.action,options:req.options},...(req.pipeline||[])]
function normalize(input){
  assert(Array.isArray(input.files)&&input.files.length,'请选择输入文件。')
  const steps=plan(input)
  assert(steps.length<=maxSteps,'工作流太长，请拆成多个批次。')
  let types=input.files.map(ext)
  return steps.map(({action,options},i)=>{
    const t=Object.hasOwn(tools,action)&&tools[action]
    assert(t&&(!i||!t.first),'第 '+(i+1)+' 步需要重新选择工具。')
    const opt=options||{}
    assert(opt&&typeof opt==='object'&&!Array.isArray(opt),'工作流参数无效。')
    assert(!opt.logo&&!opt.auxFiles&&!opt.folder&&!opt.files&&!opt.template&&!opt.output,'请在运行前通过系统对话框选择文件。')
    const {flowFilter:filter,flowEach:each}=opt
    if(filter){
      assert(['extension','nameContains','nameExcludes'].includes(filter.kind)&&typeof filter.value==='string'&&filter.value.trim()&&filter.value.length<=128,'文件筛选条件不完整。')
      if(filter.kind==='extension')types=types.filter(x=>x===filter.value)
    }
    if(each)assert(t.iterative&&Number.isSafeInteger(each.limit)&&each.limit>=1&&each.limit<=maxIterations,'请检查逐个处理的工具与条数限制。')
    if(!i&&filter?.kind==='extension'&&!types.length)types=[filter.value]
    assert(types.some(x=>accepts(t,x)),'第 '+(i+1)+' 步「'+t.title+'」不接受上一步的输出格式。')
    const output=opt.format==='png'||opt.outputFormat==='both'?t.variants:t.output
    types=output.includes('*')?types.filter(x=>accepts(t,x)):output
    const settings={...opt}
    if(opt.rowFilter)settings.row_filter={field:opt.rowFilter.column,operator:opt.rowFilter.op==='notEmpty'?'not_empty':opt.rowFilter.op,value:opt.rowFilter.value}
    return {action,options:settings,t}
  })
}
function selectFiles(paths,t,filter){
  return paths.filter(p=>{
    if(!accepts(t,ext(p)))return false
    if(!filter)return true
    if(filter.kind==='extension')return ext(p)===filter.value
    const contains=path.basename(p).toLowerCase().includes(filter.value.toLowerCase())
    return filter.kind==='nameContains'?contains:!contains
  })
}
async function snapshot(config){
  const data=[]
  const files=[...config.files,...config.auxFiles||[],config.template,config.logo].filter(Boolean)
  if(config.folder){
    for(const f of await fs.promises.readdir(config.folder,{withFileTypes:true})){
      if(f.isFile())files.push(path.join(config.folder,f.name))
    }
  }
  for (const f of [...new Set(files)].sort()) {
    const s=await fs.promises.stat(f)
    assert(s.isFile(),'需要普通文件，无法读取 '+path.basename(f))
    const hash=createHash('sha256')
    for await(const block of fs.createReadStream(f))hash.update(block)
    data.push([f,s.size,hash.digest('hex')])
  }
  return createHash('sha256').update(JSON.stringify(data)).digest('hex')
}
async function execute(config, invoke, progress, stop){
  const steps=normalize(config)
  const request=config.requestId||randomUUID()
  const inputVersion=await snapshot(config)
  let current=config.files,last,skipped=0
  const ids=[],reasons=[]
  const pipeline=steps.length>1||!!steps[0].options.flowEach
  for(const [index,step] of steps.entries()){
    const {action,options,t}=step
    const source=selectFiles(current,t,options.flowFilter)
    skipped+=current.length-source.length
    if(!source.length){
      if(!last)throw Error('筛选后没有可处理的文件，请检查条件。')
      reasons.push(t.title+' 没有匹配文件，后续步骤未执行。')
      break
    }
    assert(!options.flowEach||source.length<=options.flowEach.limit,'输入数量超过「'+t.title+'」的循环上限。')
    const groups=options.flowEach?source.map(p=>[p]):[source]
    const next=[]
    for(const [n,files] of groups.entries()){
      if(stop())throw Error('已停止，先前写入的结果仍可在任务记录中查看。')
      const phase=(index+1)+' / '+steps.length+' · '+t.title
      progress(phase,n+1,groups.length)
      const output=pipeline?path.join(config.output,String(index+1).padStart(2,'0')+'-'+t.title,...(options.flowEach?[String(n+1).padStart(4,'0')]:[])):config.output
      const args={op:'run',action,files,output,options,phase:pipeline?phase:'',inputVersion,
        requestId:request+'_'+index+'_'+n}
      if(!index){
        for (const k of ['template','folder','auxFiles','logo'])if(config[k])args[k]=config[k]
      }
      if(!index&&!n)args.recipe={...config,requestId:undefined,example:undefined,fix:undefined}
      last=await invoke(args)
      ids.push(last.id)
      const needsReview=(last.items||[]).some(i=>i.state==='review')
      const uncertain=new Set((last.items||[]).filter(i=>i.state==='review'&&i.source).map(i=>i.source))
      for(const item of last.items||[]){
        if(item.state==='review')reasons.push(phase+' · '+(item.reason||item.label))
        if(item.state!=='done'||!item.file||uncertain.has(item.source)||needsReview&&['monthly','invoice'].includes(action))continue
        const f=path.resolve(output,item.file)
        assert(!path.relative(output,f).startsWith('..')&&fs.statSync(f).isFile(),'上游文件已移动，无法继续执行。')
        next.push(f)
      }
    }
    current=[...new Set(next)]
    if(!current.length&&index+1<steps.length){
      reasons.push(t.title+' 没有可自动沿用的结果，请先核对。')
      break
    }
  }
  if(pipeline){
    last={...last,steps:ids,status:reasons.length?'review':last.status,
      summary:'本次共执行 '+ids.length+' 个任务，过滤 '+skipped+' 份。下列为最后一项的结果，可在任务记录中查看与撤销每一步。'+(reasons.length?' '+reasons.slice(0,3).join(' / '):'')}
  }
  return last
}
module.exports={execute,snapshot,normalize,tools}
