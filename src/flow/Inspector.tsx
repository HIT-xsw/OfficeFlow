import {ArrowRight, Cable, CircleAlert, CornerDownRight, Link2, Trash2, X} from 'lucide-react'
import {StepIcon, type Picked} from './FlowCanvas'
import {
  amountColumns, columns, documents, engines, includes, label, needsValue, operators, patterns, titles,
  vacantLinks, type Bindings, type Config, type Issue, type Step, type Workflow,
} from './workflow'

type InspectorProps = {
  flow:Workflow
  picked:Picked
  issue?:Issue
  bindings:Bindings
  bind:(next:Bindings)=>void
  pick:(next:Picked)=>void
  change:(next:Workflow)=>void
  remove:()=>void
  add:(step:Step)=>void
  reset:()=>void
}
function description(flow:Workflow, id:Step) {
  const {scene} = flow
  switch (id) {
    case 'source': return scene === 'monthly'
      ? '配置运行时选择待汇总的报表，首行为列名。'
      : '配置运行时选择 Excel 或 CSV 名单。首行为列名，其余每行是一条记录。'
    case 'each': return includes(flow,'branch')
      ? '逐行检查条件，符合的记录继续处理，其余记录走跳过分支。'
      : '遍历表格中的数据行。需要筛选记录时，在此步骤后添加条件分支。'
    case 'branch': return '按表格中的一列判断每行是否继续。'
    case 'skip': return '当前行不参与后续处理，循环继续读取下一条记录。'
    case 'action': return {
      notice:'配置运行时选择通知模板。模板中的双花括号字段与名单列名对应。',
      archive:'按名单核对文件夹中的个人材料。勾选每人必须提交的材料。',
      monthly:'选择各份报表中的金额列。各文件应使用一致的字段名。',
    }[scene]
    case 'output': return {
      notice:'按行生成 PDF。使用本机 Office 引擎前，请确认已安装对应软件。',
      archive:'按人整理匹配的材料。缺件或匹配不唯一时，请在结果中复核。',
      monthly:'输出逐条核对信息和汇总结果。异常记录需在结果中复核。',
    }[scene]
  }
}

export default function Inspector({flow,picked,issue,bindings,bind,pick,change,remove,add,reset}:InspectorProps) {
  const {scene,settings:s} = flow
  const patch = (values:Partial<Config>)=>change({...flow,settings:{...s,...values}})
  const id = typeof picked === 'string'?picked:null
  const gaps = vacantLinks(flow)
  const upNext = id && flow.links.filter(([a])=>a===id)
  return <aside className="ofw-inspector" aria-label="步骤设置">
    <div className="ofw-inspector-title">
      <strong>{id?'步骤设置':picked?'连线设置':'流程概览'}</strong>
      {picked && <button title="返回流程概览" aria-label="返回流程概览" onClick={()=>pick(null)}><X size={16}/></button>}
    </div>
    <div className="ofw-fields">
      {issue && <div className="ofw-fix">
        <span><CircleAlert size={15}/>{issue.reason}</span>
        {!includes(flow,issue.step)? <button onClick={()=>add(issue.step)}>补上步骤</button>
          : gaps.length? <button onClick={()=>change({...flow,links:[...flow.links,...gaps]})}><Cable size={14}/>补齐连线</button>
          : picked!==issue.step && <button onClick={()=>pick(issue.step)}>前往设置</button>}
      </div>}
      {!picked && <>
        <h3>{titles[scene]}</h3>
        <p>点击步骤修改参数。拖动节点两侧的圆点连接步骤，选中后可按 Delete 删除。</p>
        <div className="ofw-next">
          {flow.nodes.map(n=><button key={n.id} onClick={()=>pick(n.id)}>
            <StepIcon scene={scene} id={n.id}/>{label(scene,n.id)}
          </button>)}
        </div>
        {!includes(flow,'branch') && <button className="ofw-secondary" onClick={()=>add('branch')}>添加条件分支</button>}
        <button className="ofw-secondary" onClick={reset}>恢复内置模板</button>
      </>}
      {Array.isArray(picked) && <>
        <h3><Link2 size={18}/>{label(scene,picked[0])}<ArrowRight size={14}/>{label(scene,picked[1])}</h3>
        <p>{picked[0]==='branch' ? (picked[1]==='skip'?'条件不满足时，当前行会被跳过。':'条件满足时，当前行会进入处理步骤。') :
          '连线决定记录传递的方向。断开后需重新连接，才能配置运行。'}</p>
      </>}
      {id && <>
        <h3><StepIcon scene={scene} id={id}/>{label(scene,id)}</h3>
        <p>{description(flow,id)}</p>
        {id==='branch' && <>
          <label>判断列
            <select value={s.column} onChange={e=>patch({column:e.target.value as Config['column']})}>
              {columns.map(c=><option key={c}>{c}</option>)}
            </select>
          </label>
          {s.column==='自定义列' && <label>列名
            <input maxLength={80} value={bindings.column} placeholder="输入实际表头" onChange={e=>bind({...bindings,column:e.target.value})}/>
          </label>}
          <label>判断条件
            <select value={s.op} onChange={e=>patch({op:e.target.value as Config['op']})}>
              {Object.entries(operators).map(([op,text])=><option key={op} value={op}>{text}</option>)}
            </select>
          </label>
          {needsValue(s.op) && <label>比较值
            <input maxLength={200} value={bindings.value} placeholder="输入比较内容" onChange={e=>bind({...bindings,value:e.target.value})}/>
          </label>}
        </>}
        {id==='each' && !includes(flow,'branch') && <button className="ofw-secondary" onClick={()=>add('branch')}>添加条件分支</button>}
        {id==='action' && scene==='notice' && <>
          <label>文件命名
            <select value={s.pattern} onChange={e=>patch({pattern:e.target.value as Config['pattern']})}>
              {patterns.map(p=><option key={p}>{p}</option>)}
            </select>
          </label>
          <p>命名字段须在输入名单中存在。</p>
        </>}
        {id==='action' && scene==='archive' && documents.map(doc=>{
          const checked = !!s.required?.includes(doc)
          return <label key={doc} className="ofw-check"><input type="checkbox" checked={checked}
            disabled={checked && s.required?.length===1}
            onChange={()=>patch({required:documents.filter(item=>item===doc?!checked:s.required?.includes(item))})}/>{doc}</label>
        })}
        {id==='action' && scene==='monthly' && <>
          <label>金额列
            <select value={s.amount} onChange={e=>patch({amount:e.target.value as Config['amount']})}>
              {amountColumns.map(a=><option key={a}>{a}</option>)}
            </select>
          </label>
          {s.amount==='自定义列' && <label>金额列名
            <input value={bindings.amount} maxLength={80} placeholder="输入实际表头" onChange={e=>bind({...bindings,amount:e.target.value})}/>
          </label>}
        </>}
        {id==='output' && scene==='notice' && <>
          <label>PDF 引擎
            <select value={s.engine} onChange={e=>patch({engine:e.target.value as Config['engine']})}>
              {Object.entries(engines).map(([engine,text])=><option key={engine} value={engine}>{text}</option>)}
            </select>
          </label>
          <label className="ofw-check"><input type="checkbox" checked={!!s.docx} onChange={e=>patch({docx:e.target.checked})}/>同时保留 DOCX</label>
        </>}
        {((id==='branch'&&(s.column==='自定义列'||needsValue(s.op))) || (id==='action'&&s.amount==='自定义列')) &&
          <p className="ofw-private">手填内容仅本次使用，不写入本地模板和导出文件。</p>}
        {upNext && upNext.length>0 && <div className="ofw-next">
          <strong>{id==='branch'?'分支走向':'下一步'}</strong>
          {[...upNext].sort((a,b)=>Number(a[1]==='skip')-Number(b[1]==='skip')).map(([,to])=>
            <button key={to} onClick={()=>pick(to)}>
              {id==='branch' && <span className={to==='skip'?'no':'yes'}>{to==='skip'?'否':'是'}</span>}
              <CornerDownRight size={15}/>{label(scene,to)}
            </button>)}
        </div>}
      </>}
    </div>
    {picked && <div className="ofw-remove"><button onClick={remove}>
      <Trash2 size={15}/>{id===null?'删除连线':(id==='branch'||id==='skip')?'移除条件分支':'删除步骤'}
    </button></div>}
  </aside>
}
