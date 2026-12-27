'use strict'
// Run against the extracted installer copy, never the user's installed app.
// node tests/workflow-window.cjs [artifacts/check 纸舟-…/OfficeFlow.exe]
const { _electron } = require('playwright')
const assert = require('node:assert/strict')
const fs = require('node:fs')
const os = require('node:os')
const path = require('node:path')

function installerCopy() {
  const artifacts = fs.realpathSync(path.resolve(__dirname, process.argv[2]?path.dirname(path.dirname(path.resolve(process.argv[2]))):'../artifacts/lite'))
  const copies = fs.readdirSync(artifacts, { withFileTypes: true })
    .filter(d => d.isDirectory() && d.name.startsWith('check 纸舟-'))
    .map(d => path.join(artifacts, d.name, 'OfficeFlow.exe'))
    .filter(file => fs.existsSync(file))
    .sort((a, b) => fs.statSync(path.dirname(b)).mtimeMs - fs.statSync(path.dirname(a)).mtimeMs)
  const target = process.argv[2] ? path.resolve(process.argv[2]) : copies[0]
  assert(target && copies.includes(target), '请选择 artifacts/check 纸舟-*/OfficeFlow.exe 解压副本')
  const dir = path.dirname(target)
  assert(!fs.existsSync(path.join(dir, 'portable.flag')), '安装包副本不应带有绿色版标记')
  assert.equal(fs.realpathSync(target), target)
  return target
}

async function exercise(page, dir, sandbox) {
  page.setDefaultTimeout(15000)
  const button = name => page.getByRole('button', { name, exact: true })
  const openEditor = async () => {
    await page.getByRole('navigation').getByRole('button', { name: '工作流', exact: true }).click()
    await page.locator('.react-flow__node').first().waitFor()
  }
  const picker = page.getByLabel('切换工作流')
  const input = page.locator('.ofw-actions input[type=file]')
  const column = page.getByLabel('判断列')
  const condition = page.getByLabel('判断条件')
  const value = page.getByLabel('比较值')
  const sampleRoot = path.join(sandbox, 'runs', 'examples')
  const batches = () => fs.existsSync(sampleRoot)
    ? fs.readdirSync(sampleRoot).filter(name => name.startsWith('notice-')) : []

  async function runNotice(expected, skipped, review) {
    const before = new Set(batches())
    await button('配置运行').click()
    await button('载入示例').click()
    await page.locator('.chosen').first().waitFor()
    assert.equal(await page.getByText(/按工作流筛选「编号」/).count(), skipped ? 1 : 0)
    await button('开始处理').click()
    const line = page.locator('.result-line')
    await line.waitFor({ timeout: 45000 })
    const summary = await line.innerText()
    assert(summary.includes('新增 ' + expected.length + ' 份'), summary)
    assert(summary.includes(review + ' 项待核对'), summary)
    assert.equal(await page.locator('.badge.skipped').count(), skipped)
    // Assert actual files in the new batch, independently of the success banner.
    const created = batches().filter(name => !before.has(name))
    assert.equal(created.length, 1)
    const output = path.join(sampleRoot, created[0], '处理结果')
    const pdfs = fs.readdirSync(output).filter(name => /\.pdf$/i.test(name)).sort()
    assert.deepEqual(pdfs, expected)
    for (const name of pdfs) {
      assert.equal(fs.readFileSync(path.join(output, name)).subarray(0, 5).toString('ascii'), '%PDF-')
    }
    console.log('notice', pdfs.join(', '), 'skipped', skipped, 'review', review)
  }

  await openEditor()
  for (const [scene, title] of [['monthly', '月报汇总'], ['archive', '报名归档'], ['notice', '批量通知']]) {
    const file = scene + '.officeflow.json'
    const buffer = fs.readFileSync(path.join(dir, 'Templates', scene, file))
    await input.setInputFiles({ name: file, mimeType: 'application/json', buffer })
    await page.locator('.ofw-toast').filter({ hasText: '已载入「' + title + '」' }).waitFor()
    assert.equal(await picker.inputValue(), scene)
  }
  await button('移除条件分支').click()
  await button('保存').click()
  await page.locator('.ofw-toast').filter({ hasText: '已保存到本机' }).waitFor()
  await runNotice(['001_林知夏.pdf', '002_陈鸣.pdf'], 0, 1)

  await openEditor()
  await button('添加步骤').click()
  await page.locator('.ofw-library').getByRole('button', { name: '条件分支', exact: true }).click()
  await column.selectOption('编号')
  await condition.selectOption('eq')
  await value.fill('002')
  await button('保存').click()
  await page.locator('.ofw-toast').filter({ hasText: '已保存到本机' }).waitFor()
  const saved = await page.evaluate(() => localStorage.getItem('officeflow.workflow.v1.notice'))
  assert(saved && !saved.includes('"002"'), '比较值不得写入已保存的模板')
  await page.reload()
  await openEditor()
  assert.equal(await page.locator('.ofw-origin').innerText(), '已保存')
  assert.equal(await column.inputValue(), '编号')
  assert.equal(await condition.inputValue(), 'eq')
  assert.equal(await value.inputValue(), '')
  assert.equal(await button('配置运行').getAttribute('aria-disabled'), 'true')
  await value.fill('002')
  await runNotice(['002_陈鸣.pdf'], 2, 0)
}

async function main() {
  const executablePath = installerCopy()
  const temp = fs.realpathSync(os.tmpdir())
  const sandbox = fs.mkdtempSync(path.join(temp, 'officeflow-workflow-'))
  const env = { ...process.env, OFFICEFLOW_SANDBOX: sandbox, TEMP: sandbox, TMP: sandbox,
    LOCALAPPDATA: sandbox, APPDATA: sandbox }
  delete env.ELECTRON_RUN_AS_NODE
  delete env.OFFICEFLOW_PORTABLE
  let app
  try {
    console.log('Testing', path.basename(path.dirname(executablePath)))
    app = await _electron.launch({ executablePath, env, timeout: 50000, args: [
      '--test-session', '--disable-gpu', '--disable-background-networking', '--user-data-dir=' + sandbox,
    ] })
    const page = await app.firstWindow({ timeout: 25000 })
    const errors = []
    page.on('pageerror', e => errors.push(e.message))
    const state = await app.evaluate(({ app, BrowserWindow }) => ({
      profile: app.getPath('userData'), session: app.getPath('sessionData'),
      hidden: BrowserWindow.getAllWindows().every(w => !w.isVisible()),
    }))
    assert.deepEqual(state, { profile: sandbox, session: sandbox, hidden: true })
    await exercise(page, path.dirname(executablePath), sandbox)
    assert.deepEqual(errors, [])
    console.log('PASS workflow | packaged templates, save/reload, baseline and filtered PDF outputs')
  } finally {
    if (app) await app.close()
    assert.equal(path.dirname(fs.realpathSync(sandbox)), temp)
    assert.match(path.basename(sandbox), /^officeflow-workflow-[A-Za-z0-9]{6}$/)
    fs.rmSync(sandbox, { recursive: true, maxRetries: 4, retryDelay: 200 })
  }
}

main().catch(error => { console.error(error); process.exitCode = 1 })
