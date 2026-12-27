type Props = {action: string; options: Record<string, any>; set: (key: string, value: any) => void}

export function DataFields({action, options, set}: Props) {
  const field = (key: string, title: string, hint = '自动识别') =>
    <label className="field">{title}<input value={options[key] ?? ''} placeholder={hint}
      onChange={e => set(key, e.target.value)} /></label>
  const select = (key: string, title: string, choices: string[][]) =>
    <label className="field">{title}<select value={options[key] ?? choices[0][0]} onChange={e => set(key, e.target.value)}>
      {choices.map(([id, text]) => <option key={id} value={id}>{text}</option>)}
    </select></label>
  switch (action) {
    case 'sheetSplit':
      return <>
        {field('groupColumn', '按列分组', '如部门，留空按行拆分')}
        {!options.groupColumn?.trim() && <label className="field">每份数据行数<input type="number" min={1} max={200000}
          value={options.rowsPerFile ?? ''} placeholder="500" onChange={e => set('rowsPerFile', e.target.value)} /></label>}
        <p className="hint">每个源表单独拆分，保留表头。公式按文本保留，分组值为空或为公式的行会单列待核。</p>
      </>
    case 'sheetCheck':
      return <>
        {field('idColumn', '主键列')}
        {field('requiredColumns', '必填列', '如姓名,部门，留空检查全部列')}
        <p className="hint">跨文件查重，保留输入编号的前导零。空白整行跳过。</p>
      </>
    case 'sheetClean':
      return <p className="hint">修剪首张可见工作表的普通文本首尾空白，移除简单表的空行。含公式或复杂引用时保留行号，请在副本中重算公式。</p>
    case 'compare':
      return <>{field('idColumn', '两份表的主键列')}<p className="hint">第一份为原表，第二份为新表。公式仅比较原文。</p></>
    case 'merge':
      return <p className="hint">按列名对齐各表，保留来源和行号。合并副本的单元格为文本，不执行公式。</p>
    case 'monthly':
      return <p className="hint">仅提供明细。重复编号、汇总行和未重算公式需要复核。草稿不计入待核行。</p>
    case 'groupZip':
      return <>
        {select('groupBy', '打包依据', [['prefix', '文件名首个下划线前的文字'], ['folder', '所在文件夹']])}
        <p className="hint">{options.groupBy === 'folder' ? '不同路径的同名文件夹分别打包。' : '例如 财务_张三.pdf 和 财务_李四.pdf 放入同一包，缺少下划线的文件待核。'}</p>
      </>
    case 'archive': {
      const categories = ['照片', '申请表', '证明']
      const required: string[] = options.required ?? categories
      return <>
        <div className="field-pair">{field('idColumn','编号列')}{field('nameColumn','姓名列')}</div>
        {select('packBy', '打包方式', [['person','逐人打包'], ['department','逐人打包并按部门汇集']])}
        {options.packBy === 'department' && field('departmentColumn','部门列')}
        <p className="hint">至少勾选一种必交材料。已交的可选材料一并归档。</p>
        {categories.map(kind => <label className="checkline" key={kind}>
          <input type="checkbox" checked={required.includes(kind)} disabled={required.length === 1 && required.includes(kind)}
            onChange={e => set('required', e.target.checked ? [...required, kind] : required.filter(k => k !== kind))} />{kind}
        </label>)}
      </>
    }
    case 'invoice':
      return <>
        {select('language','图片与扫描件文字识别', [['auto','自动 · 优先中文'],['zh','中文'],['en','英文'],['offline','本地 Tesseract']])}
        <p className="hint">每份文件放一张发票，优先读 XML 字段。按发票号码、日期和价税合计核对，保留全部来源。仅在本次所选文件内去重，不联网验真。红字票和冲突票不计入。</p>
      </>
    case 'ocr':
    case 'pdfWord':
    case 'pdfExcel':
      return <>
        {select('reviewRows','逐行核对', [['auto','扫描页和识别异常行'],['all','全部行（含文字层）']])}
        <p className="hint">核对页可按原页和行号更正文字或金额。{action === 'pdfExcel' ? '识别到编号及金额表头后，另列跨页明细候选。待核金额仅放在文本列，核准后才能求和。' : '原文件不改动。'}</p>
      </>
    default: return null
  }
}
