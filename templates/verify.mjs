// Headless verification from the source checkout. The default mode only reads
// JSON / CSV. --engine runs the three exact presets against generated examples.
import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import fs from 'node:fs'
import os from 'node:os'
import path from 'node:path'
import { fileURLToPath } from 'node:url'
import api from './source-api.mjs'
const {compile,emptyBindings,inspect,parseWorkflow,preset,titles}=api

const base = fs.realpathSync(fileURLToPath(new URL('.', import.meta.url)))
const args = process.argv.slice(2)
const useEngine = args.length === 1 && args[0] === '--engine'
const fixtures = {
  notice: {
    csv:['培训名单.csv'],
    files:['001_林知夏.pdf', '002_陈鸣.pdf'],
    reviews:['003'],
  },
  archive: {
    csv:['报名名单.csv'],
    files:['归档-001_张华.zip', '报名核对清单.xlsx'],
    reviews:['017','026'],
  },
  monthly: {
    csv:['一部月报.csv','二部月报.csv'],
    files:['月报核对表.xlsx','月报汇总-草稿.xlsx'],
    reviews:['一部月报.csv','二部月报.csv'],
  },
}

function read(file) {
  const stat = fs.lstatSync(file)
  assert(stat.isFile() && stat.size <= 32768, '工作流须为 32 KB 以内的普通文件')
  const obj = parseWorkflow(fs.readFileSync(file, 'utf8'))
  // Use the same normalization path as the editor's JSON export.
  const normalized = parseWorkflow(JSON.stringify(obj))
  assert.deepEqual(obj, normalized)
  const demo = {column:'演示列', value:'虚构比较值', amount:'演示金额'}
  const issue = inspect(obj, demo)
  assert(!issue, issue?.reason)
  compile(obj, demo)
  return obj
}

const csvText = file => fs.readFileSync(file,'utf8').replace(/^\uFEFF/,'').replace(/\r\n/g,'\n').trimEnd()
const source = (scene, file) => path.join(base,scene,file)
function checkPreset(scene) {
  const flow = read(source(scene, scene+'.officeflow.json'))
  assert.deepEqual(flow, preset(scene), scene+' 示例已偏离内置流程')
  const options = compile(flow, emptyBindings)
  for (const file of fixtures[scene].csv) {
    const entries = csvText(source(scene,file)).split('\n')
    assert(entries.length>1 && entries.every(line => line.split(',').length === entries[0].split(',').length))
    assert(!entries.some(line => /(?:^|,)\s*[=+@]/.test(line)), '示例禁止含公式')
  }
  console.log('✓', titles[scene], flow.nodes.length, '个步骤，导入、导出和参数编译通过')
  return options
}

function command(scratch, request) {
  const engine = path.resolve(process.env.OFFICEFLOW_ENGINE_DIR||path.join(base,'../bin/engine'),'OfficeFlow.Engine.exe')
  const proc = spawnSync(engine,[scratch],{
    encoding:'utf8', windowsHide:true, timeout:60000,
    input:JSON.stringify(request)+'\n',
  })
  assert(!proc.error && proc.status===0, '未能运行 Windows x64 本地引擎，请先完成 npm run engine')
  const reply = JSON.parse(proc.stdout.trim())
  assert(reply.ok, reply.error)
  return reply.result
}

function run(scratch, scene, options) {
  const sample = command(scratch,{op:'example',action:scene})
  const fixture = fixtures[scene]
  assert.deepEqual(sample.files.map(file=>path.basename(file)),fixture.csv)
  const files = fixture.csv.map(file=>source(scene,file))
  files.forEach((file,i)=>assert.equal(csvText(file),csvText(sample.files[i]),'CSV 与当前应用示例不同'))
  if (options.rowFilter) {
    const {column,op,value} = options.rowFilter
    options.row_filter = {field:column,operator:op==='notEmpty'?'not_empty':op,value}
  }
  const output = path.join(scratch,scene)
  const result = command(scratch,{op:'run',action:scene,files,output,options,
    template:sample.template,folder:sample.folder})
  assert.equal(result.status,'review')
  assert.deepEqual(fs.readdirSync(output).sort(),[...fixture.files].sort())
  for (const file of fixture.files) {
    const bytes = fs.readFileSync(path.join(output,file))
    assert(bytes.length>10 && bytes.toString('ascii',0,2)===(file.endsWith('.pdf')?'%P':'PK'))
  }
  const reviews = result.items.filter(row=>row.state==='review')
  assert.equal(reviews.length,fixture.reviews.length)
  for(const key of fixture.reviews) assert(reviews.some(row=>row.key.includes(key)))
  if (scene==='monthly') {
    assert(result.summary.includes('1280.50') && reviews.every(row=>row.reason.includes('金额冲突')))
  }
  if (scene==='notice') assert(reviews[0].reason.includes('报到地点'))
  if (scene==='archive') {
    assert(reviews.some(row=>row.reason.includes('缺少照片')))
    assert(reviews.some(row=>row.reason.includes('申请表有 2 份')))
  }
  console.log('✓', titles[scene],result.summary)
}

if (args.length && !useEngine) {
  for (const file of args) {
    assert(/\.officeflow\.(zip|json)$/i.test(file),'请传入 .officeflow.json 或 .officeflow.zip 文件，或单独使用 --engine')
    const stat=fs.lstatSync(file)
    assert(stat.isFile()&&stat.size<=api.MAX_PACKAGE,'请选择 256 KB 以内的普通文件')
    const data=fs.readFileSync(file)
    const flow=file.toLowerCase().endsWith('.zip') ? await api.openPackage(data) : api.readRecipe(data.toString('utf8'))
    api.checkRecipe(flow)
    const scene=flow.format==='officeflow'
    const issue=scene?inspect(flow,emptyBindings):api.validate(flow,{})
    console.log('✓',path.basename(file),scene?titles[flow.scene]:'多步流程',issue?'结构通过，运行前需要手填参数':'结构和参数通过')
  }
} else {
  const {checkCommunity}=await import('./community.mjs')
  await checkCommunity()
  const plans = Object.keys(fixtures).map(scene=>[scene,checkPreset(scene)])
  if (useEngine) {
    const temp=fs.realpathSync(process.env.OFFICEFLOW_TEST_DIR||os.tmpdir())
    const scratch=fs.mkdtempSync(path.join(temp,'of-verify-'))
    try {
      for (const [scene,options] of plans) run(scratch,scene,options)
    } finally {
      const real=fs.realpathSync(scratch)
      if(real===scratch && path.dirname(real)===temp && /^of-verify-[a-z0-9]{6}$/i.test(path.basename(real))) {
        fs.rmSync(real,{recursive:true})
      }
    }
  }
}
