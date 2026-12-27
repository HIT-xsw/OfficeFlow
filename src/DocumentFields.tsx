type Props = { action: string; options: Record<string, any>; set: (key: string, value: any) => void }

export function DocumentFields({ action, options, set }: Props) {
  const font = <label className="field">字体
    <input value={options.font ?? '微软雅黑'} onChange={event => set('font', event.target.value)}
      placeholder="请输入本机字体名称" maxLength={62} />
  </label>
  switch (action) {
    case 'wordStyle':
      return <>
        <label className="field">段落样式名称或 ID
          <input value={options.style ?? 'Normal'} onChange={event => set('style', event.target.value)} placeholder="例如 正文、标题 1" />
        </label>
        <div className="field-pair">{font}
          <label className="field">字号（磅）
            <input type="number" min="5" max="96" step="0.5" value={options.fontSize ?? 12}
              onChange={event => set('fontSize', event.target.value)} />
          </label>
        </div>
        <p className="hint">只调整匹配段落内已有文字的字体和字号，保留加粗、颜色和编号。Normal 通常对应正文。请检查换行和分页。</p>
      </>
    case 'wordCheck':
      return <p className="hint">检查正文、表格、页眉和页脚中的双花括号字段及提示占位控件。结果会标明位置。手工留白和业务必填项需另行确认。</p>
    case 'pptFont':
      return <>{font}<p className="hint">同时处理文字、母版、图表文字和备注。图片中的文字不会变化。导出后请检查缺字和文本框溢出。</p></>
    case 'pptMerge':
      return <p className="hint">按左侧文件顺序合并。页面尺寸需一致。保留关联的版式、图片、图表和备注，分节和自定义放映不会迁移。</p>
    case 'pptSplit':
      return <p className="hint">每页生成一份可编辑的 PPTX，保留关联的版式和备注。若存在指向其他页面的链接，将提示核对。</p>
    case 'pptImages':
    case 'pptLong':
      return <>
        <label className="field">排版引擎
          <select value={options.engine === 'word' ? 'word' : 'libreoffice'} onChange={event => set('engine', event.target.value)}>
            <option value="libreoffice">内置 LibreOffice</option>
            <option value="word">本机 Microsoft PowerPoint</option>
          </select>
        </label>
        <p className="hint">{action === 'pptLong'
          ? '按幻灯片顺序垂直拼接，单页长边 1280 像素。总高度超过 30,000 像素时，请先拆分。'
          : '逐页输出 PNG 图片，长边 1920 像素。'}动画和音视频会转为静态画面。请检查隐藏页及字体替换。</p>
      </>
    case 'pdfRotate':
      return <>
        <label className="field">顺时针旋转
          <select value={options.rotation ?? '90'} onChange={event => set('rotation', event.target.value)}>
            <option value="90">90°（向右）</option><option value="180">180°（倒转）</option><option value="270">270°（向左）</option>
          </select>
        </label>
        <label className="field">需要旋转的页码
          <input value={options.pages ?? ''} onChange={event => set('pages', event.target.value)} placeholder="留空旋转全部，例如 1,3-5" />
        </label>
        <p className="hint">保留全部页面及原有顺序。同一页重复出现只旋转一次。</p>
      </>
    case 'officeUpgrade':
      return <p className="hint">使用 LibreOffice 将 DOC、XLS、PPT 另存为 DOCX、XLSX、PPTX。请使用未加密、无宏的文件，转换后核对公式、图表和分页。</p>
    default:
      return null
  }
}
