'use strict'

// Windows x64, no downloads or package installation at build time.
const fs = require('node:fs')
const path = require('node:path')
const { spawnSync } = require('node:child_process')
const { createHash } = require('node:crypto')

const root = path.resolve(__dirname, '..')
const name = 'OfficeFlow-win-x64'
const full=process.argv.includes('--full')
const target = path.join(root, 'artifacts',process.env.OFFICEFLOW_RELEASE==='1'?'rc':'',full?'full':'lite')
const dist = path.join(root, 'node_modules', 'electron', 'dist')
const bin = path.join(root, 'bin', 'engine')
const icon = path.join(root, 'public', 'logo.ico')

function checkFile(file) {
  const stat = fs.lstatSync(file, { throwIfNoEntry: false })
  if (!stat || !stat.isFile() || !stat.size) throw Error('缺少完整文件 ' + file)
}

function checkX64(file) {
  checkFile(file)
  const fd = fs.openSync(file, 'r')
  try {
    const header = Buffer.alloc(64)
    const pe = Buffer.alloc(6)
    fs.readSync(fd, header, 0, header.length, 0)
    fs.readSync(fd, pe, 0, pe.length, header.readUInt32LE(60))
    if (header.readUInt16LE() !== 0x5a4d || pe.readUInt32LE() !== 0x4550 || pe.readUInt16LE(4) !== 0x8664) {
      throw Error('需要 Windows x64 格式的可执行文件 ' + file)
    }
  } finally { fs.closeSync(fd) }
}

function copy(from, to, omit = []) {
  fs.cpSync(from, to, {
    recursive: true, force: false, errorOnExist: true,
    filter(file) {
      if (omit.includes(path.relative(from, file))) return false
      if (fs.lstatSync(file).isSymbolicLink()) throw Error('不收集符号链接或目录联接 ' + file)
      return true
    },
  })
}

function invoke(exe, args) {
  const result = spawnSync(exe, args, { cwd: __dirname, windowsHide: true, stdio: 'inherit' })
  if (result.error) throw result.error
  if (result.status !== 0) throw Error('构建工具失败 ' + exe + ' (' + result.status + ')')
}

function sha256(file) {
  const h = createHash('sha256')
  const fd = fs.openSync(file, 'r')
  try {
    const chunk = Buffer.allocUnsafe(1024 * 1024)
    for (let size; (size = fs.readSync(fd, chunk, 0, chunk.length, null)) > 0;) h.update(chunk.subarray(0, size))
  } finally { fs.closeSync(fd) }
  return h.digest('hex')
}

function build() {
  if (process.platform !== 'win32' || process.arch !== 'x64') throw Error('请在 Windows x64 上使用 64 位 Node.js 构建。')
  const windows = process.env.SystemRoot || 'C:\\Windows'
  const csc = path.join(windows, 'Microsoft.NET', 'Framework64', 'v4.0.30319', 'csc.exe')
  const powershell = path.join(windows, 'System32', 'WindowsPowerShell', 'v1.0', 'powershell.exe')
  const setup = !process.argv.includes('--portable-only')
  if (process.argv.slice(2).some(arg => !['--portable-only','--full'].includes(arg))) throw Error('可选参数为 --portable-only 和 --full。')
  const pkg = JSON.parse(fs.readFileSync(path.join(root, 'package.json'), 'utf8'))
  if (pkg.main !== 'desktop/main.cjs') throw Error('请复核 Electron 入口。')
  const portable = path.join(target, name)
  const archive = path.join(target, name + '.zip')
  const installer = path.join(target, 'OfficeFlow-Setup-win-x64.exe')
  const hashes = path.join(target, 'OfficeFlow-SHA256SUMS.txt')
  const outputs = setup ? [archive, installer] : [archive]
  if (fs.existsSync(target) && fs.lstatSync(target).isSymbolicLink()) throw Error('artifacts 不能是目录联接。')
  for (const file of [portable, ...outputs, hashes]) {
    if (fs.existsSync(file)) throw Error('请先备份并移走已有输出，尤其是便携版 UserData。已有文件 ' + file)
  }
  checkX64(path.join(dist, 'electron.exe'))
  checkX64(path.join(bin, 'OfficeFlow.Engine.exe'))
  for (const item of ['icudtl.dat', 'resources.pak', 'LICENSE', 'LICENSES.chromium.html', 'locales/zh-CN.pak']) {
    checkFile(path.join(dist, item))
  }
  for (const item of ['desktop/main.cjs', 'desktop/preload.cjs', 'dist/index.html']) checkFile(path.join(root, item))
  if (setup) checkFile(csc)
  checkFile(powershell)
  const hasIcon = fs.existsSync(icon)
  if (hasIcon) checkFile(icon)

  // A new staging folder means neither the developer's data nor UserData created
  // by a previous launch can be packed. No recursive delete of old builds.
  fs.mkdirSync(target, {recursive:true})
  const stage = fs.mkdtempSync(path.join(target, '.of-'))
  const folder = path.join(stage, name)
  const zip = path.join(stage, path.basename(archive))
  const exe = path.join(stage, path.basename(installer))
  const app = path.join(folder, 'resources', 'app')
  copy(dist, folder, [
    path.join('resources', 'default_app.asar'), path.join('resources', 'app.asar'),
    path.join('resources', 'app'), 'UserData', 'portable.flag',
  ])
  fs.renameSync(path.join(folder, 'electron.exe'), path.join(folder, 'OfficeFlow.exe'))
  fs.mkdirSync(app, {recursive:true})
  for (const dir of ['desktop', 'dist', 'bin/engine']) {
    const src=path.join(root,dir)
    const files=fs.readdirSync(src,{recursive:true,withFileTypes:true}).filter(f=>f.isFile())
    for (const file of files) {
      if (/\.(?:db|log|sqlite|sqlite3|bak|tmp|csv|xlsx|docx|zip)$/i.test(file.name)) throw Error('请先检查待分发目录 '+dir+' 中的 '+file.name)
    }
    copy(src,path.join(app,dir),['OfficeFlow.Engine.pdb'])
  }
  for (const dir of fs.readdirSync(path.join(root,'templates'),{withFileTypes:true})) {
    if (dir.isDirectory()&&['notice','archive','monthly'].includes(dir.name)) copy(path.join(root,'templates',dir.name),path.join(folder,'Templates',dir.name))
  }
  copy(path.join(root,'templates','community'),path.join(folder,'Templates','community'))
  for(const file of ['README.md','CONTRIBUTING.md']) fs.copyFileSync(path.join(root,'templates',file),path.join(folder,'Templates',file))
  fs.copyFileSync(path.join(root, 'package.json'), path.join(app, 'package.json'), fs.constants.COPYFILE_EXCL)
  if (hasIcon && !fs.existsSync(path.join(app, 'dist', 'logo.ico'))) {
    fs.copyFileSync(icon, path.join(app, 'dist', 'logo.ico'), fs.constants.COPYFILE_EXCL)
  }
  const {packs}=require('../desktop/components.cjs')
  if(full){
    const location=path.resolve(process.env.OFFICEFLOW_PACKS||path.join(root,'components','packs'))
    const embedded=path.join(app,'packs')
    fs.mkdirSync(embedded)
    for(const component of Object.values(packs))for(const [name,digest] of component.files){
      const source=path.join(location,name)
      checkFile(source)
      if(sha256(source)!==digest) throw Error('原始组件校验失败 '+name)
      fs.copyFileSync(source,path.join(embedded,name),fs.constants.COPYFILE_EXCL)
    }
  }
  const legal=path.join(app,'dist','licenses')
  fs.mkdirSync(legal,{recursive:true})
  for(const name of ['NOTICE','LICENSE','THIRD_PARTY.md','PRIVACY.md','SECURITY.md']){
    checkFile(path.join(root,name))
    fs.copyFileSync(path.join(root,name),path.join(legal,name))
  }
  fs.writeFileSync(path.join(legal,'components.json'),JSON.stringify({edition:full?'full':'lite',packs},null,2))
  fs.writeFileSync(path.join(folder, 'portable.flag'), 'OfficeFlow portable\r\n', {flag:'wx'})
  checkFile(path.join(app, 'bin', 'engine', 'OfficeFlow.Engine.exe'))
  invoke(powershell, ['-NoProfile', '-NonInteractive', '-File', path.join(__dirname,'archive.ps1'), folder, zip])
  checkFile(zip)

  if (setup) {
    // Use a relative resource name to avoid ambiguity when the checkout path contains a comma.
    const resource = path.relative(__dirname, zip)
    invoke(csc, [
      '/nologo', '/codepage:65001', '/target:winexe', '/platform:x64', '/optimize+',
      '/reference:System.Windows.Forms.dll', '/reference:System.Drawing.dll',
      '/reference:System.IO.Compression.dll', '/reference:Microsoft.CSharp.dll',
      '/win32manifest:setup.manifest', '/resource:' + resource + ',OfficeFlow.zip',
      ...(hasIcon ? ['/win32icon:' + icon] : []),
      '/out:' + exe, 'Setup.cs',
    ])
    checkX64(exe)
  }
  const sums = [zip, ...(setup ? [exe] : [])].map(f => sha256(f) + '  ' + path.basename(f))
  fs.renameSync(folder, portable)
  fs.renameSync(zip, archive)
  if (setup) fs.renameSync(exe, installer)
  fs.writeFileSync(hashes, sums.join('\r\n') + '\r\n', {flag:'wx'})
  fs.rmdirSync(stage)
  console.log('OfficeFlow ' + pkg.version + ' · ' + target + '\n' + sums.join('\n'))
}

try { build() }
catch (error) { console.error(error.message); process.exitCode = 1 }
