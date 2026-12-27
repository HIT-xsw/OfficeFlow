// A shareable recipe is a bounded, declarative graph. Nothing in it is a command,
// a filesystem reference, a React component or a user-supplied expression.
export const titles = {notice: '批量通知', archive: '报名归档', monthly: '月报汇总'} as const
export type Scene = keyof typeof titles
export const steps = ['source', 'each', 'branch', 'skip', 'action', 'output'] as const
export type Step = typeof steps[number]
export type Link = [Step, Step]
export type Point = {x: number; y: number}
export type Block = Point & {id: Step}
export const documents = ['照片', '申请表', '证明'] as const
export const engines = {builtin: '内置引擎', word: 'Microsoft Word', libreoffice: 'LibreOffice'} as const
export const patterns = ['{{编号}}_{{姓名}}', '{{姓名}}_{{编号}}', '{{编号}}'] as const
export const operators = {notEmpty: '不为空', empty: '为空', eq: '等于', ne: '不等于', contains: '包含'} as const
export const columns = ['姓名', '编号', '单位', '报到地点', '部门', '项目', '金额', '状态', '自定义列'] as const
export const amountColumns = ['自动识别', '金额', '费用', '支出', '合计', '自定义列'] as const
export type Config = {
  column: typeof columns[number]
  op: keyof typeof operators
  engine?: keyof typeof engines
  pattern?: typeof patterns[number]
  docx?: boolean
  required?: (typeof documents[number])[]
  amount?: typeof amountColumns[number]
}
export type Workflow = {
  format: 'officeflow'
  version: 1
  scene: Scene
  nodes: Block[]
  links: Link[]
  settings: Config
}
// Kept in the UI only. Never persist values, including when saving a draft.
export type Bindings = {column: string; value: string; amount: string}
export const emptyBindings: Bindings = {column: '', value: '', amount: ''}
export const needsValue = (op: Config['op']) => op !== 'notEmpty' && op !== 'empty'

export function label(scene: Scene, id: Step): string {
  const names = {
    source: scene === 'monthly' ? '读取月报' : '读取名单',
    each: '逐行循环', branch: '条件分支', skip: '跳过此行',
    action: {notice: '填写通知', archive: '核对材料', monthly: '汇总金额'}[scene],
    output: {notice: '导出 PDF', archive: '按人归档', monthly: '输出汇总表'}[scene],
  }
  return names[id]
}

// The branch and its negative terminal form a pair. Back-edges are impossible:
// the only loop is the bounded per-row iteration performed by the batch engine.
export function route(branch: boolean): Link[] {
  return branch
    ? [['source','each'],['each','branch'],['branch','skip'],['branch','action'],['action','output']]
    : [['source','each'],['each','action'],['action','output']]
}
export const includes = (flow: Workflow, id: Step) => flow.nodes.some(n => n.id === id)
export const linked = (flow: Workflow, from: Step, to: Step) => flow.links.some(([a,b]) => a === from && b === to)
export function vacantLinks(flow: Workflow) {
  return route(includes(flow, 'branch')).filter(([a,b]) => includes(flow,a) && includes(flow,b) && !linked(flow,a,b))
}
export const NODE_W = 180
export const NODE_H = 76
export function place(id: Step, branch: boolean): Block {
  const [x,y] = {
    source: [0,0], each: [1,0], branch:[1,1], skip:[0,1],
    action: [1,branch ? 2 : 1], output:[2,branch ? 2 : 1],
  }[id]
  return {id, x:x*247, y:y*146}
}
export function preset(scene: Scene): Workflow {
  const branch = scene === 'notice'
  const settings: Config = {column: scene === 'monthly' ? '金额' : '姓名', op:'notEmpty'}
  if (scene === 'notice') Object.assign(settings, {engine:'builtin', pattern:patterns[0], docx:false})
  if (scene === 'archive') settings.required = [...documents]
  if (scene === 'monthly') settings.amount = '自动识别'
  return {
    format:'officeflow', version:1, scene, settings,
    nodes:steps.filter(k => branch || (k !== 'branch' && k !== 'skip')).map(k => place(k,branch)),
    links:route(branch),
  }
}

export function toggleStep(flow: Workflow, id: Step, point?: Point): Workflow {
  const pair = id === 'branch' || id === 'skip'
  const targets: Step[] = pair ? ['branch', 'skip'] : [id]
  const removing = includes(flow, id)
  const branched = pair ? !removing : includes(flow,'branch')
  let nodes = flow.nodes.filter(n => !targets.includes(n.id))
  if (pair) {
    // Keep hand-placed nodes intact when toggling a branch.
    nodes = nodes.map(n => {
      const before = place(n.id, !branched)
      return before.x === n.x && before.y === n.y ? place(n.id, branched) : n
    })
  }
  if (!removing) for (const target of targets) {
    const origin = place(target, branched)
    const node = point ? {id:target, x:point.x+(target === 'skip' ? -247 : 0), y:point.y} : origin
    if (nodes.some(n => Math.abs(n.x-node.x)<NODE_W && Math.abs(n.y-node.y)<NODE_H)) {
      node.x = Math.max(...nodes.map(n => n.x)) + 247
    }
    nodes.push(node)
  }
  const after = {...flow, nodes}
  const links = route(branched).filter(([a,b]) => includes(after,a) && includes(after,b) &&
    (linked(flow,a,b) || targets.includes(a) || targets.includes(b) || (pair && removing && a === 'each')))
  return {...after,links}
}

function check(valid: unknown): asserts valid {
  if (!valid) throw new Error('模板格式有误，或包含不支持的步骤和参数。')
}
function exact(obj: unknown, keys: string[]): asserts obj is Record<string,unknown> {
  check(!!obj && typeof obj === 'object' && !Array.isArray(obj))
  const actual = Object.keys(obj)
  check(actual.length === keys.length && actual.every(k => keys.includes(k)))
}
function choice<T extends string>(input: unknown, choices: readonly T[]): T {
  check(typeof input === 'string' && choices.includes(input as T))
  return input as T
}
function coordinate(n: unknown) {
  check(typeof n === 'number' && Number.isFinite(n) && Math.abs(n)<=10000)
  return Math.round(n)
}
export function parseWorkflow(raw: string): Workflow {
  if (raw.length > 32768) throw new Error('模板超过 32 KB。请导入工作流 JSON 文件。')
  let obj: unknown
  try { obj = JSON.parse(raw.replace(/^\uFEFF/,'')) }
  catch { throw new Error('无法解析 JSON。请检查文件是否完整。') }
  exact(obj, ['format','version','scene','settings','nodes','links'])
  check(obj.format === 'officeflow' && obj.version === 1)
  const scene = choice(obj.scene, Object.keys(titles) as Scene[])
  const result = preset(scene)
  const s = obj.settings
  exact(s, Object.keys(result.settings))
  const settings: Config = {column:choice(s.column,columns), op:choice(s.op,Object.keys(operators) as Config['op'][])}
  if (scene === 'notice') {
    settings.engine = choice(s.engine, Object.keys(engines) as (keyof typeof engines)[])
    settings.pattern = choice(s.pattern, patterns)
    check(typeof s.docx === 'boolean')
    settings.docx = s.docx
  }
  if (scene === 'archive') {
    check(Array.isArray(s.required) && s.required.length > 0 && s.required.length <= documents.length)
    settings.required = s.required.map(item => choice(item,documents))
    check(new Set(settings.required).size === settings.required.length)
  }
  if (scene === 'monthly') settings.amount = choice(s.amount,amountColumns)
  result.settings = settings
  check(Array.isArray(obj.nodes) && obj.nodes.length <= steps.length)
  result.nodes = obj.nodes.map(n => {
    exact(n, ['id','x','y'])
    return {id:choice(n.id,steps), x:coordinate(n.x), y:coordinate(n.y)}
  })
  check(new Set(result.nodes.map(n => n.id)).size === result.nodes.length)
  check(includes(result,'branch') === includes(result,'skip'))
  check(Array.isArray(obj.links) && obj.links.length <= 5)
  result.links = []
  for (const pair of obj.links) {
    check(Array.isArray(pair) && pair.length===2)
    const link = vacantLinks(result).find(([a,b]) => a===pair[0] && b===pair[1])
    check(link)
    result.links.push(link)
  }
  return result
}

export type Issue = {step: Step; reason: string}
export function inspect(flow: Workflow, bindings: Bindings): Issue | undefined {
  for (const step of ['source','each','action','output'] as const) {
    if (!includes(flow,step)) return {step,reason:'请添加「'+label(flow.scene,step)+'」'}
  }
  const gap = vacantLinks(flow)[0]
  if (gap) return {step:gap[0],reason:'缺少连线：'+label(flow.scene,gap[0])+' → '+label(flow.scene,gap[1])}
  const s = flow.settings
  if (includes(flow,'branch')) {
    if (s.column==='自定义列' && !bindings.column.trim()) return {step:'branch',reason:'请填写筛选列名'}
    if (needsValue(s.op) && !bindings.value.trim()) return {step:'branch',reason:'请填写比较值'}
  }
  if (s.amount==='自定义列' && !bindings.amount.trim()) return {step:'action',reason:'请填写金额列名'}
}

export function compile(flow: Workflow, bindings: Bindings): Record<string,unknown> {
  const valid = parseWorkflow(JSON.stringify(flow))
  const issue = inspect(valid, bindings)
  if (issue) throw new Error(issue.reason)
  const s = valid.settings
  const options: Record<string,unknown> = {}
  if (includes(valid,'branch')) options.rowFilter = {
    column:s.column === '自定义列' ? bindings.column.trim() : s.column,
    op:s.op, value:needsValue(s.op) ? bindings.value.trim() : '',
  }
  if (valid.scene === 'notice') {
    options.engine = s.engine
    options.namePattern = s.pattern
    options.outputFormat = s.docx ? 'both' : 'pdf'
  }
  if (valid.scene === 'archive') options.required = s.required
  if (valid.scene === 'monthly' && s.amount !== '自动识别') {
    options.amountColumn = s.amount === '自定义列' ? bindings.amount.trim() : s.amount
  }
  return options
}
