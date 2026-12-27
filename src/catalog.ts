import {MailOpen,FolderArchive,Sheet,TableProperties,Split,FileStack,Files,FileOutput,Stamp,Images,Presentation,Replace,FileImage,ScanText,FileText,ImageDown,FolderSync,CopyCheck,FolderTree,FileArchive,ReceiptText,ContactRound,FileType,PictureInPicture2,Image, FileSpreadsheet, type LucideIcon} from 'lucide-react'

export type Tool={id:string,title:string,sub:string,group:string,icon:LucideIcon,ext:string[],tone:string,multi:boolean}
export const scenes=['notice','archive','monthly'] as const
const xl='xlsx csv',img='jpg png jpeg bmp',office='docx pptx xlsx'
function item(id:string,title:string,sub:string,icon:LucideIcon,group:string,extensions:string,tone:string,multi=true):Tool{
  return {id,title,sub,group,icon,ext:extensions?extensions.split(' '):[],tone,multi}
}
export const catalog:Tool[]=[
 item('notice','批量通知书','从 Excel 名单套用模板，逐人生成 PDF',MailOpen,'场景',xl,'teal',false),
 item('archive','报名材料归档','按编号整理附件，查缺并逐人打包',FolderArchive,'场景',xl,'amber',false),
 item('monthly','月报汇总','合并部门回件，核对重复编号与金额',Sheet,'场景',xl,'blue'),
 item('merge','合并表格','按列名对齐多张表，导出 Excel',TableProperties,'表格',xl,'teal'),
 item('pdfMerge','合并 PDF','按选择顺序合成一份文件',FileStack,'PDF','pdf','red'),
 item('replace','文档批量替换','替换 Word 或 PPT 中的指定文字',Replace,'文档','docx pptx','blue'),
 item('resize','图片压缩与转换','调整尺寸与方向，转换 JPG 或 PNG',ImageDown,'图片',img,'violet'),
 item('rename','批量重命名','为副本加上统一的前缀和序号',FolderSync,'文件','','amber'),
 item('compare','表格比对','按编号逐项对照两份表格',Sheet,'表格',xl,'teal'),
 item('pdfSplit','拆分 PDF','将每一页另存为独立 PDF',Split,'PDF','pdf','red'),
 item('ocr','提取文字 OCR','识别图片或扫描文档，输出文本',ScanText,'图片','pdf png jpg jpeg','violet'),
 item('pdfWord','PDF 转 Word','提取可编辑文字，复杂排版需复核',FileText,'PDF','pdf','blue'),
 item('pdfExcel','PDF 转 Excel','提取候选表格，逐项核对列与数值',FileSpreadsheet,'PDF','pdf','teal'),
 item('pdfImages','PDF 转图片','逐页渲染为 PNG 文件',FileImage,'PDF','pdf','red'),
 item('pdfPpt','PDF 转 PPT','保留页面外观，生成图片式幻灯片',Presentation,'PDF','pdf','amber'),
 item('pdfPages','PDF 提取与重排','按指定顺序选择需要的页面',Files,'PDF','pdf','red'),
 item('pdfCompress','PDF 无损压缩','压缩内容流，体积未减小时不另存',FileType,'PDF','pdf','red'),
 item('officePdf','Office 转 PDF','调用已安装的 Microsoft Office 或 LibreOffice',FileOutput,'文档',office,'red'),
 item('pdfWatermark','PDF 加水印','为多份 PDF 添加文字水印',Stamp,'PDF','pdf','red'),
 item('imagesPdf','图片合成 PDF','把多张照片合成一份 PDF',Images,'图片','jpg png jpeg','violet'),
 item('photo','证件照裁剪','按规格居中裁剪并检查文件大小',ContactRound,'图片',img,'blue'),
 item('imageWatermark','图片加水印','在图片副本上平铺文字标记',Image,'图片',img,'violet'),
 item('pptAssets','提取 PPT 图片','将演示文稿里的图片打成 ZIP',Presentation,'文档','pptx','amber'),
 item('pptText','提取 PPT 文字','按幻灯片提取文字至 TXT',FileType,'文档','pptx','amber'),
 item('invoice','发票候选台账','提取文本型数电发票信息，同票号归组待核',ReceiptText,'表格','pdf xml ofd','teal'),
 item('classify','按类型分类','按扩展名创建文件夹并复制归档',FolderTree,'文件','','amber'),
 item('duplicates','重复文件检查','按文件内容比对，生成核对清单',CopyCheck,'文件','','teal'),
 item('zip','文件打包','将选中的文件压缩为 ZIP',FileArchive,'文件','','amber')
]
export const toolById=(id:string)=>catalog.find(t=>t.id===id)??catalog[0]
export const baseName=(path:string)=>path.split(/[\\/]/).at(-1)||path
export type Row={label:string;key:string;state:string;reason:string;file:string;kind?:string;cached?:boolean;unchanged?:boolean;rowId?:string;missing?:string[]}
export type Batch={id:string;created:string;status:string;summary:string;output:string;action:string;items:Row[];added?:number;reused?:number;kept?:string[];canUndo?:boolean;previews?:number}
export type Options=Record<string,any>
export type Input={files:string[];output:string;folder?:string;template?:string;example?:string;fix?:string}
export type Config=Input & {action:string;options:Options}
export interface Info{version:string;engine:boolean;data:string;runtime:string;office:boolean[];libre:boolean}
export type TaskProgress={step:string;index:number;total:number}
export type Api={task:(p:Record<string,any>)=>Promise<any>; select:(kind:string,extensions?:string[],multi?:boolean)=>Promise<string[]>;show:(p:string)=>Promise<void>;info:()=>Promise<Info>;control:(cmd:string)=>Promise<boolean>;progress:(fn:(val:TaskProgress)=>void)=>()=>void}
declare global { interface Window { office:Api } }
export const client=window.office
export const status=(b:Batch)=>({review:'待核对',done:'已完成',undone:'已撤销',failed:'处理失败',interrupted:'已中断'}[b.status]||'进行中')
export function initial(action:string,opts:Options={}):Config{
 const defaults:Options={
  namePattern:'{{编号}}_{{姓名}}',engine:action==='officePdf'?'word':'builtin',outputFormat:'pdf',
  templateText:'报到通知书\n\n{{姓名}}，您好！\n\n请代表{{单位}}参加本次活动。\n报到地点：{{报到地点}}\n\n请携带本通知书按时报到。\n\n会务组',language:'auto',prefix:'材料',text:'仅供办理业务使用',
  width:action==='photo'?'295':'',height:action==='photo'?'413':'',quality:'94',minKB:'20',maxKB:'100',rotate:'0',format:'jpg',pages:'1'
 }
 if(action!=='photo'){delete defaults.minKB;delete defaults.maxKB}
 return {action,files:[],output:'',options:{...defaults,...opts}}
}
