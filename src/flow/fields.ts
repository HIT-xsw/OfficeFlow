// Only bounded, non-personal values are portable. Text is kept in the current
// editing session, outside snapshots, undo history and downloaded files.
export type Field = {
  key:string; title:string; kind:'choice'|'number'|'flag'|'pages'|'text'|'color'
  initial:string; options?:[string,string][]; min?:number; max?:number; optional?:boolean
}
const choice = (key:string,title:string,options:[string,string][]):Field =>
  ({key,title,kind:'choice',initial:options[0][0],options})
const number = (key:string,title:string,min:number,max:number,initial=''):Field =>
  ({key,title,kind:'number',min,max,initial,optional:initial===''})
const text = (key:string,title:string,initial='',optional=true):Field =>
  ({key,title,kind:'text',initial,optional})
const flag = (key:string,title:string):Field => ({key,title,kind:'flag',initial:'false'})
const color = (key:string,title:string,initial:string):Field =>
  ({key,title,kind:'color',initial,optional:initial===''})
const pages = (optional:boolean):Field =>
  ({key:'pages',title:'页码与顺序（如 3,1-2）',kind:'pages',initial:optional?'':'1',optional})
const language = choice('language','识别语言',[['auto','自动'],['zh','中文'],['en','英文'],['offline','离线 OCR 组件']])
const reviewRows = choice('reviewRows','逐行核对',[['auto','扫描页和异常行'],['all','全部行（含文字层）']])
const engine = choice('engine','导出引擎',[['builtin','内置引擎'],['word','Microsoft Office'],['libreoffice','LibreOffice']])
const rotation:[string,string][] = [['90','90°'],['180','180°'],['270','270°']]
const rotate = choice('rotate','顺时针旋转',[['0','保留原方向'],...rotation])
const quality = number('quality','JPEG 质量',15,100,'94')
const format = choice('format','图片格式',[['jpg','JPG'],['png','PNG']])
const font = text('font','字体名称','微软雅黑',false)
const id = text('idColumn','编号列名')
const name = text('nameColumn','姓名列名')
const opacity = number('watermarkOpacity','水印不透明度（%）',5,95,'32')
const mark = [text('text','水印文字','仅供办理业务使用',false),opacity]
const background = color('background','背景色','#ffffff')
const dimensions = [number('width','宽度（像素）',1,10000),number('height','高度（像素）',1,10000)]
const fields:Record<string,Field[]> = {
  notice:[engine,choice('namePattern','文件名规则',[
    ['{{编号}}_{{姓名}}','编号 + 姓名'],['{{姓名}}_{{编号}}','姓名 + 编号'],['{{编号}}','仅编号']]),
    choice('outputFormat','输出格式',[['pdf','PDF'],['both','PDF 和 Word（需模板）']])],
  archive:[choice('packBy','归档方式',[['person','按人'],['department','逐人并按部门汇集']]),
    choice('required','必交材料',['照片+申请表+证明','照片+申请表','照片+证明','申请表+证明','照片','申请表','证明'].map(s=>[s,s])),id,name],
  compare:[id],
  monthly:[id,text('amountColumn','金额列名'),text('departmentColumn','部门列名'),text('projectColumn','项目列名')],
  sheetSplit:[text('groupColumn','拆分依据列（优先）'),number('rowsPerFile','每份行数',1,200000,'500')],
  sheetCheck:[id,text('requiredColumns','必填列名（逗号分隔）')],
  invoice:[language],
  groupZip:[choice('groupBy','分组方式',[['prefix','下划线前的名称'],['folder','上一级文件夹']])],
  pdfPages:[pages(false)], pdfRotate:[choice('rotation','顺时针旋转',rotation),pages(true)],
  pdfWatermark:mark, imageWatermark:[...mark,format,quality],
  recipientMark:[text('purpose','水印用途','仅供办理业务使用'),opacity],
  photo:[number('width','宽度（像素）',1,10000,'295'),number('height','高度（像素）',1,10000,'413'),
    number('minKB','最小体积（KB）',0,50000,'20'),number('maxKB','最大体积（KB）',1,50000,'100'),
    color('photoBackground','更换背景色',''),number('tolerance','背景容差',10,150,'55'),
    flag('printSheet','生成排版照'),quality,rotate],
  resize:[...dimensions,format,quality,rotate,background],
  replace:[text('search','查找文字','',false),text('replacement','替换为（空白即删除）')],
  rename:[text('prefix','文件名前缀','材料',false)],
  ocr:[language,reviewRows],pdfWord:[language,reviewRows],pdfExcel:[language,reviewRows],
  officePdf:[engine],pptImages:[engine],pptLong:[engine],
  wordStyle:[text('style','样式名','Normal',false),font,number('fontSize','字号（磅）',5,96,'12')],
  pptFont:[font],
}
export const rowActions = new Set(['notice','archive','monthly','sheetSplit','sheetCheck'])
export const fieldsFor = (action:string) => Object.hasOwn(fields,action) ? fields[action] : []
export const initialOptions = (action:string):Record<string,string> =>
  Object.fromEntries(fieldsFor(action).filter(f=>f.kind!=='text').map(f=>[f.key,f.initial]))

export function accepts(f:Field, value:unknown) {
  if (typeof value !== 'string') return false
  if (!value) return !!f.optional
  switch (f.kind) {
    case 'flag': return value==='true'||value==='false'
    case 'choice': return f.options!.some(([v])=>v===value)
    case 'color': return /^#[a-f0-9]{6}$/i.test(value)
    case 'number': return /^(0|[1-9]\d{0,7})$/.test(value) && +value>=f.min! && +value<=f.max!
    case 'pages': return value.length<=256 && value.split(',').every(part=>{
      const match=/^([1-9]\d{0,4})(?:-([1-9]\d{0,4}))?$/.exec(part)
      return !!match && (!match[2]||Number(match[2])>=Number(match[1]))
    })
    case 'text': return value.trim().length>0 && value.length<=240 &&
      !/[\u0000-\u001f]/.test(value) && (f.key!=='prefix'||!/[\\/:*?"<>|]/.test(value))
  }
}
