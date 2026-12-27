import { catalog } from '../src/catalog.ts'
import { canIterate, firstOnly, outputsFor, MAX_STEPS, MAX_ITERATIONS } from '../src/flow/ports.ts'
import { writeFileSync } from 'node:fs'
const tools = Object.fromEntries(catalog.map(t => [t.id,{
  title:t.title, input:t.ext, multiple:t.multi, iterative:canIterate(t.id), first:firstOnly(t.id),
  output:outputsFor(t.id), variants:outputsFor(t.id,{outputFormat:'both',format:'png'})
}]))
writeFileSync(new URL('../desktop/tools.json', import.meta.url),JSON.stringify({
  version:1,maxSteps:MAX_STEPS,maxIterations:MAX_ITERATIONS,tools
},null,2)+'\n')
