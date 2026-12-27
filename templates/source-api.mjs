// Bundle the trusted checkout's validators in memory. Template files are
// always data. Their paths and contents never become source or import targets.
import { buildSync } from 'esbuild'
import { fileURLToPath } from 'node:url'

const {outputFiles} = buildSync({
  stdin:{
    contents:['flowPack','pipeline','ports','fields','workflow'].map(name=>"export * from './src/flow/"+name+"'").join('\n'),
    resolveDir:fileURLToPath(new URL('..',import.meta.url)),
  },
  bundle:true, write:false, format:'esm', platform:'browser', target:'es2022', minify:true,
  define:{'process.env.NODE_ENV':'"production"','window.office':'undefined'},
})
const code=outputFiles[0].text+'\n//# sourceURL=officeflow-validator.js\n'
export default await import('data:text/javascript;base64,'+Buffer.from(code).toString('base64'))
