import assert from 'node:assert/strict'
import {unzipSync,zipSync} from 'fflate'
import {checkCommunity} from '../templates/community.mjs'
import api from '../templates/source-api.mjs'

function flow(...actions) {
  const plan=api.emptyChain()
  actions.forEach((action,i)=>{
    const n=api.newOperation(action,'n'+i)
    if(i) plan.links.push(['n'+(i-1),n.id])
    plan.nodes.push(n)
    plan.layout[n.id]=api.point(i)
  })
  return plan
}

async function test() {
  await checkCommunity()
  for(const [action] of api.tools) {
    const plan=flow(action)
    assert(api.outputsFor(action).length||action==='wordCheck','需声明输出格式 '+action)
    assert.equal(api.validate(plan),undefined,action)
    const copy=await api.openPackage(await api.buildPackage(plan))
    assert.deepEqual(copy,plan)
    const [step]=api.compileChain(copy,{n0:{search:'虚构测试'}})
    assert.equal(step.action,action)
    if (api.canIterate(action)) {
      copy.nodes[0].each=100
      assert.equal(api.compileChain(copy,{n0:{search:'虚构测试'}})[0].options.flowEach.limit,100)
    }
  }
  console.log('✓',api.tools.size,'个工具均已验证默认参数、格式、ZIP 往返和运行接口')
  const plan=flow('pdfImages','resize','imagesPdf','pdfWatermark')
  plan.nodes[1].each=19
  plan.nodes[1].filter={kind:'nameContains'}
  plan.nodes[1].options.width='900'
  plan.nodes[2].filter={kind:'extension',extension:'jpg'}
  plan.nodes.reverse()
  const sensitive='仅供虚构演示'
  const compiled=api.compileChain(plan,{n1:{fileKeyword:sensitive},n3:{text:'水印'+sensitive}})
  assert.deepEqual(compiled.map(s=>s.action),['pdfImages','resize','imagesPdf','pdfWatermark'])
  assert.equal(compiled[1].options.flowEach.limit,19)
  assert.equal(compiled[1].options.flowFilter.value,sensitive)
  assert.equal(compiled[1].options.width,'900')
  assert.equal(compiled[2].options.flowFilter.value,'jpg')
  assert.equal(compiled[3].options.text,'水印'+sensitive)
  const bytes=await api.buildPackage(plan)
  assert(!Buffer.from(bytes).includes(Buffer.from(sensitive)))
  assert.throws(()=>api.compileChain(copyRecipe(plan),{}),/关键词/)
  const moved=copyRecipe(plan)
  moved.layout.n1.x-=90
  const entries=unzipSync(bytes)
  assert.equal(JSON.parse(Buffer.from(entries['manifest.json'])).minimumApp,'1.0.0-rc.1')
  assert.deepEqual(unzipSync(await api.buildPackage(moved))['workflow.json'],entries['workflow.json'])
  const rows=flow('notice','pdfMerge')
  rows.nodes[0].row={column:'编号',op:'eq'}
  assert.deepEqual(api.compileChain(rows,{n0:{rowValue:'002'}})[0].options.rowFilter,{column:'编号',op:'eq',value:'002'})
  const any=flow('rename','pdfImages')
  any.nodes[1].filter={kind:'extension',extension:'pdf'}
  assert.equal(api.validate(any),undefined)
  assert.equal(api.validate(flow('officeUpgrade','officePdf')),undefined)
  assert.equal(api.validate(flow('pdfWord','replace','wordStyle')),undefined)
  assert(api.validate(flow('pdfWord','imagesPdf')))
  assert(api.validate(flow('wordCheck','rename')))
  assert(api.validate(flow('merge','archive')))
  const changed=(edit,base=plan)=>{const bad=copyRecipe(base); edit(bad);return bad}
  const badPlans=[
    changed(v=>v.nodes[0].options.text='私密'),
    changed(v=>v.nodes[0].script='不可执行'),
    changed(v=>v.nodes[0].action='toString'),
    changed(v=>v.nodes[0].action='untrusted'),
    changed(v=>v.nodes[0].version=2),
    changed(v=>v.nodes[0].id='__proto__'),
    changed(v=>v.nodes[2].each=1001),
    changed(v=>v.nodes[2].each=0.7),
    changed(v=>v.nodes[2].options.width='-2'),
    changed(v=>v.nodes[1].filter.extension='../../file'),
    changed(v=>v.links[2]=['n2','n0']),
    changed(v=>v.links[1]=['n0','n2']),
    changed(v=>v.links[0]=['n0','missing']),
    changed(v=>v.layout.n1.x=1e10),
    changed(v=>v.layout.n2.path='C:\\unsafe'),
    changed(v=>v.nodes[0].each=100,flow('merge')),
    flow(...Array(25).fill('rename')),
  ]
  for(const bad of badPlans) assert.throws(()=>api.parseChain(bad))
  const disconnected=changed(v=>v.links.pop())
  assert.throws(()=>api.compileChain(disconnected,{}),/连通/)
  await assert.rejects(api.buildPackage(disconnected))
  const corrupt=bytes.slice()
  corrupt[100]^=1
  const invalid=[
    corrupt,bytes.subarray(0,bytes.length-1),new Uint8Array(256*1024+1),
    Buffer.concat([bytes,Buffer.from('extra')]),
    zipSync({...entries,'../other':Buffer.from('x')},{level:0}),
    zipSync({...entries,'macro.js':Buffer.from('x')},{level:0}),
    zipSync(entries,{level:6}),
    zipSync({...entries,'layout.json':new Uint8Array(40000)},{level:0}),
    zipSync({...entries,'manifest.json':Buffer.from('{}')},{level:0}),
  ]
  for(const archive of invalid) await assert.rejects(api.openPackage(archive))
  console.log('✓ 条件、迭代、手填值隔离、布局分离、端口检查和',badPlans.length+invalid.length,'个无效模板/包')
}
function copyRecipe(flow) { return api.readRecipe(JSON.stringify(flow)) }
test().catch(e=>{console.error(e.message);process.exitCode=1})
