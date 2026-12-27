/** The executor and editor use the same extension contract. An empty array
 * means there is no file to pass on. '*' preserves input extensions. */
export const MAX_STEPS = 24
export const MAX_ITERATIONS = 1000

const outputTypes: Record<string, string[]> = {
  notice:['pdf'], archive:['zip','xlsx'], monthly:['xlsx'],
  merge:['xlsx'], compare:['xlsx'], invoice:['xlsx'],
  sheetSplit:['xlsx'], sheetClean:['xlsx'], sheetCheck:['xlsx'],
  pdfMerge:['pdf'], pdfSplit:['pdf'], pdfPages:['pdf'], pdfRotate:['pdf'],
  pdfCompress:['pdf'], pdfWatermark:['pdf'], pdfWord:['docx'], pdfExcel:['xlsx'],
  pdfImages:['png'], pdfPpt:['pptx'], officePdf:['pdf'], imagesPdf:['pdf'],
  replace:['*'], wordStyle:['docx'], wordCheck:[], officeUpgrade:['docx','xlsx','pptx'],
  pptMerge:['pptx'], pptSplit:['pptx'], pptFont:['pptx'], pptImages:['png'], pptLong:['png'],
  pptAssets:['zip'], pptText:['txt'], ocr:['txt'], photo:['jpg'],
  imageWatermark:['jpg'], resize:['jpg'], recipientMark:['png','pdf'],
  rename:['*'], classify:['*'], duplicates:['xlsx'], zip:['zip'], groupZip:['zip'],
}

const first = new Set(['notice','archive','recipientMark'])
const wholeBatch = new Set(['merge','compare','pdfMerge','pptMerge','imagesPdf','zip','groupZip',
  'monthly','archive','notice','recipientMark','invoice','duplicates'])
export const firstOnly = (action:string) => first.has(action)
export const canIterate = (action:string) => Object.hasOwn(outputTypes, action) && !wholeBatch.has(action)

export function outputsFor(action:string, options:Record<string,any> = {}):string[] {
  if (!Object.hasOwn(outputTypes, action)) return []
  if (action==='notice' && options.outputFormat==='both') return ['pdf','docx']
  if ((action==='imageWatermark'||action==='resize') && options.format==='png') return ['png']
  return outputTypes[action].slice()
}
