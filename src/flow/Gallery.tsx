import {useEffect,useRef,useState} from 'react'
import {ArrowRight,BookOpen,X} from 'lucide-react'
import {tools} from './pipeline'
import {MINIMUM_APP,type Example} from './flowPack'

export default function Gallery({examples,close,choose}:{examples:Example[];close:()=>void;choose:(v:Example)=>void}) {
  const dialog=useRef<HTMLDialogElement>(null)
  const [type,select]=useState('全部')
  useEffect(()=>{
    const el=dialog.current!
    el.showModal()
    return ()=>el.close()
  },[])
  return <dialog className="ofp-gallery" ref={dialog} aria-label="离线模板库" onCancel={close}
    onClick={e=>{if(e.target===dialog.current) close()}}>
    <section>
      <header><BookOpen size={20}/><h2>离线模板库</h2><button aria-label="关闭模板库" onClick={close}><X size={18}/></button></header>
      <p>选择模板后先查看步骤和设置。文件和输出目录会在运行前单独选择。</p>
      <nav>{['全部',...new Set(examples.map(v=>v.group))].map(v=><button key={v} onClick={()=>select(v)}
        aria-pressed={v===type}>{v}</button>)}</nav>
      <div className="ofp-grid">{examples.filter(v=>type==='全部'||v.group===type).map(v=>{
        const recipe=v.make()
        const tool=tools.get(recipe.format==='officeflow'?recipe.scene:recipe.nodes[0].action)!
        return <article key={v.id}>
          <h3><span className={'ofw-symbol ofp-'+tool.tone}><tool.icon size={18}/></span>{v.name}</h3>
          <p>{v.steps.join(' → ')}</p>
          <dl><dt>输入</dt><dd>{v.input}</dd><dt>结果</dt><dd>{v.output}</dd></dl>
          <button data-example={v.id} aria-label={'使用'+v.name} onClick={()=>choose(v)}>使用模板<ArrowRight size={15}/></button>
        </article>
      })}</div>
      <footer>适用于纸舟 {MINIMUM_APP} 起的版本 · 只使用本机组件 · 下载社区模板后可直接导入 ZIP。</footer>
    </section>
  </dialog>
}
