// Declarative projection for GitHub reviewers. The desktop application
// independently enforces graph topology, port compatibility and value ranges.
export function schema(api) {
  const choice=values=>({enum:[...values]})
  const record=(properties,required=Object.keys(properties))=>({type:'object',properties,required,additionalProperties:false})
  const list=(items,minItems,maxItems)=>({type:'array',items,minItems,maxItems})
  const number=(minimum,maximum)=>({type:'number',minimum,maximum})
  const row={column:choice(api.columns),op:choice(Object.keys(api.operators))}
  const allowedOption=f=>{
    if(f.kind==='choice') return choice(f.options.map(([v])=>v))
    if(f.kind==='flag') return choice(['true','false'])
    const re=f.kind==='number'?'(?:0|[1-9][0-9]{0,7})':f.kind==='pages'?'[1-9][0-9]{0,4}(?:-[1-9][0-9]{0,4})?(?:,[1-9][0-9]{0,4}(?:-[1-9][0-9]{0,4})?)*':'#[0-9a-fA-F]{6}'
    return {type:'string',pattern:'^(?:'+re+')'+(f.optional?'?':'')+'$',maxLength:256}
  }
  const id={type:'string',pattern:'^n[0-9a-z]{1,16}$'}
  const fixed=choice(api.steps)
  const filter={oneOf:[
    record({kind:{const:'extension'},extension:choice(api.extensions)}),
    record({kind:choice(['nameContains','nameExcludes'])}),
  ]}
  const shared={filter,id,row:record(row)}
  const operations=Array.from(api.tools.keys()).map(action=>{
    const allowed=api.fieldsFor(action).filter(f=>f.kind!=='text')
    const options=record(Object.fromEntries(allowed.map(f=>[f.key,allowedOption(f)])))
    const op={id:{$ref:'#/$defs/id'},action:{const:action},version:{const:1},options,filter:{$ref:'#/$defs/filter'}}
    if(api.canIterate(action)) op.each={type:'integer',minimum:1,maximum:api.MAX_ITERATIONS}
    if(api.rowActions.has(action)) op.row={$ref:'#/$defs/row'}
    return record(op,['id','action','version','options'])
  })
  const single=Object.keys(api.titles).map(scene=>{
    const params=scene==='notice'?{engine:choice(Object.keys(api.engines)),pattern:choice(api.patterns),docx:{type:'boolean'}}:
      scene==='archive'?{required:{...list(choice(api.documents),1,3),uniqueItems:true}}:{amount:choice(api.amountColumns)}
    return record({format:{const:'officeflow'},version:{const:1},scene:{const:scene},settings:record({...row,...params}),
      nodes:list(record({id:fixed,x:number(-10000,10000),y:number(-10000,10000)}),4,6),
      links:list(list(fixed,2,2),3,5)})
  })
  const pipeline=record({format:{const:'officeflow.pipeline'},version:{const:1},
    nodes:list({oneOf:operations},1,api.MAX_STEPS),links:list(list(id,2,2),0,api.MAX_STEPS-1),
    layout:{type:'object',propertyNames:id,additionalProperties:record({x:number(-20000,20000),y:number(-20000,20000)})}})
  return {$schema:'https://json-schema.org/draft/2020-12/schema',title:'纸舟工作流 v1',$defs:shared,oneOf:[...single,pipeline]}
}
