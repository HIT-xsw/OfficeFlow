import assert from 'node:assert/strict'
import fs from 'node:fs'
import path from 'node:path'
import {fileURLToPath} from 'node:url'
import api from './source-api.mjs'
import {schema} from './schema.mjs'

const base=fileURLToPath(new URL('.',import.meta.url))
const repo=path.join(base,'community')
const sampleFiles={notice:['培训名单.csv'],archive:['报名名单.csv'],monthly:['一部月报.csv','二部月报.csv']}
const utf8=v=>Buffer.from(JSON.stringify(v,null,2)+'\n')
export async function checkCommunity(generate=false) {
  const index={version:1,minimumApp:api.MINIMUM_APP,templates:[]}
  function sync(file,bytes) {
    if(generate) {
      fs.mkdirSync(path.dirname(file),{recursive:true})
      fs.writeFileSync(file,bytes,{flag:'w'})
    }
    assert(fs.lstatSync(file).isFile()&&fs.readFileSync(file).equals(bytes),path.relative(base,file)+' 与可复现输出不一致')
  }
  for (const ex of api.gallery) {
    const flow=ex.make()
    const samples=(sampleFiles[ex.id]??[]).map(name=>
      fs.readFileSync(path.join(base,ex.id,name),'utf8').replace(/^\uFEFF/,'').replace(/\r\n/g,'\n').trimEnd()+'\n')
    const archive=await api.buildPackage(flow,samples)
    assert.deepEqual(await api.openPackage(archive),flow)
    const name=ex.id+'.v1.officeflow.zip'
    const file='packages/'+name
    const source='sources/'+ex.id+'.officeflow.json'
    sync(path.join(repo,file),archive)
    sync(path.join(repo,source),utf8(flow))
    if(samples.length) sync(path.join(base,ex.id,name),archive)
    index.templates.push({id:ex.id,title:ex.name,category:ex.group,version:1,file,source,
      input:ex.input,output:ex.output,steps:ex.steps,sha256:await api.sha256(archive)})
  }
  sync(path.join(repo,'catalog.json'),utf8(index))
  sync(path.join(repo,'workflow.schema.json'),Buffer.from(JSON.stringify(schema(api))+'\n'))
  sync(path.join(repo,'contracts.json'),utf8(Object.fromEntries([...api.tools].map(([id,t])=>[id,{
    input:t.ext,output:api.outputsFor(id),firstOnly:api.firstOnly(id),
    numeric:Object.fromEntries(api.fieldsFor(id).filter(f=>f.kind==='number').map(f=>[f.key,[f.min,f.max]])),
  }]))))
  console.log('✓',index.templates.length,'个社区模板的清单、源码、ZIP 和 SHA-256 均通过')
}

if (process.argv[1]&&path.resolve(process.argv[1])===fileURLToPath(import.meta.url)) {
  const args=process.argv.slice(2)
  assert(args.length===0||args.length===1&&args[0]==='--generate','仅支持 --generate')
  checkCommunity(!!args.length).catch(e=>{console.error(e.message);process.exitCode=1})
}
