'use strict'

// Run after Vite and dotnet publish. All inputs are local. No package install or network call.
const fs = require('node:fs')
const path = require('node:path')
const { createHash } = require('node:crypto')
const root = path.resolve(__dirname, '..')
const args = process.argv.slice(2)
if (args.length && (args.length !== 2 || args[0] !== '--out')) throw Error('Usage: node packaging/notices.cjs [--out directory]')
const out = args.length ? path.resolve(args[1]) : path.join(root, 'dist/licenses')
const local = name => path.join(root, name)
const json = file => JSON.parse(fs.readFileSync(local(file), 'utf8').replace(/^\uFEFF/, ''))
const sha = data => createHash('sha256').update(data).digest('hex')
const sorted = xs => xs.sort(([a], [b]) => a < b ? -1 : a > b ? 1 : 0)
const sources = []
const documents = {}
const payloads = new Map()
const licenseFiles = dir => fs.readdirSync(dir, { withFileTypes: true })
  .filter(e => e.isFile() && /^(?:licen[cs]e(?:s)?|copying|notice|third[-_ ]?party[-_ ]?notices?)(?:[.-].*)?$/i.test(e.name))
  .map(e => e.name).sort()

function add(file, bytes, origin) {
  if (!bytes.length) throw Error('Empty license: ' + origin)
  const hash = sha(bytes)
  if (documents[file] && documents[file].sha256 !== hash) throw Error('Conflicting license: ' + origin)
  documents[file] = { origin, sha256: hash }
  payloads.set(file, bytes)
  return file
}

function gather(id, dir, origin) {
  return licenseFiles(dir).map((name, i) =>
    add(id + '-' + (i + 1) + '.txt', fs.readFileSync(path.join(dir, name)), origin + '/' + name))
}

function npm() {
  const lock = json('package-lock.json')
  let n = 0
  for (const [rel, pkg] of sorted(Object.entries(lock.packages))) {
    if (!rel || pkg.dev || pkg.link) continue
    if (!rel.startsWith('node_modules/') || rel.split('/').includes('..')) throw Error('Invalid npm lock entry')
    if (!fs.existsSync(local(rel)) && pkg.optional) continue
    const actual = json(rel + '/package.json')
    if (pkg.version !== actual.version) throw Error('Reinstall npm dependencies: ' + rel)
    const name = actual.name
    const version = actual.version
    const url = 'https://www.npmjs.com/package/' + name + '/v/' + version
    const files = gather('n' + (++n), local(rel), 'npm:' + name + '@' + version)
    if (!files.length) throw Error('Missing npm license: ' + rel)
    sources.push({ group: 'npm', name, version, license: actual.license || pkg.license, url, integrity: pkg.integrity, files })
  }

  const electron = 'node_modules/electron'
  const version = fs.readFileSync(local(electron + '/dist/version'), 'utf8').trim()
  if (version !== lock.packages[electron].version) throw Error('Electron binary and lockfile do not match')
  const files = ['LICENSE', 'LICENSES.chromium.html'].map(name => {
    const ref = '../../../../' + name // resources/app/dist/licenses -> app installation root
    const text = fs.readFileSync(local(electron + '/dist/' + name))
    if (text.length === 0) throw Error('Empty Electron notice: ' + name)
    documents[ref] = { origin: 'electron/dist/' + name, sha256: sha(text) }
    return ref
  })
  sources.push({ group: 'desktop', name: 'Electron / Chromium', version, license: 'MIT + bundled third-party notices',
    url: 'https://github.com/electron/electron/releases/tag/v' + version, files })
}

function nuget() {
  const deps = json('bin/engine/OfficeFlow.Engine.deps.json')
  const assets = json('engine/obj/project.assets.json')
  const folders = [...Object.keys(assets.packageFolders), process.env.NUGET_PACKAGES].filter(Boolean)
  const framework = Object.values(assets.project.frameworks).find(x => x.runtimeIdentifierGraphPath)
  const sdk = framework && path.resolve(path.dirname(framework.runtimeIdentifierGraphPath), '../..')
  let n = 0
  let runtime = false
  for (const [key, value] of sorted(Object.entries(deps.libraries))) {
    if (value.type === 'project' && key.startsWith('OfficeFlow.Engine/')) continue
    const [name, version] = key.replace(/^runtimepack\./i, '').split('/')
    if (![name, version].every(s => s && /^[a-z0-9][a-z0-9.+_-]*$/i.test(s))) throw Error('Invalid package ID: ' + key)
    const id = name.toLowerCase()
    const dir = folders.map(f => path.join(f, id, version)).find(d => fs.existsSync(d))
    if (!dir) throw Error('Restore package before packaging: ' + key)
    const xml = fs.readFileSync(path.join(dir, id + '.nuspec'), 'utf8')
    const field = tag => xml.match(new RegExp('<' + tag + '(?:\\s[^>]*)?>([^<]+)</' + tag + '>', 'i'))?.[1]?.trim()
    const fileId = 'd' + (++n)
    // Signed nupkg archive bytes and NuGet's content hash are different checks.
    const archive = path.join(dir, id + '.' + version + '.nupkg')
    const integrity = fs.readFileSync(archive + '.sha512', 'utf8').trim()
    const metadata = JSON.parse(fs.readFileSync(path.join(dir, '.nupkg.metadata'), 'utf8').replace(/^\uFEFF/, ''))
    if (createHash('sha512').update(fs.readFileSync(archive)).digest('base64') !== integrity ||
        (value.sha512 && value.sha512 !== 'sha512-' + metadata.contentHash))
      throw Error('NuGet integrity metadata mismatch: ' + key)
    const license = field('license')
    const files = gather(fileId, dir, 'nuget:' + key)
    const snapshot = supplemental[id + '/' + version]
    if (snapshot) {
      const doc = texts[snapshot]
      const bytes = Buffer.from(doc.text)
      if (sha(bytes) !== doc.sha256) throw Error('License snapshot changed: ' + key)
      files.push(add(snapshot + '.txt', bytes, doc.source))
    }
    if (!files.length || !license) throw Error('Missing license metadata or text: ' + key)
    if (value.type === 'runtimepack') {
      runtime = true
      if (!sdk) throw Error('Unable to locate the publishing SDK')
      for (const f of ['LICENSE.txt', 'ThirdPartyNotices.txt'])
        files.push(add('sdk-' + f, fs.readFileSync(path.join(sdk, f)), 'dotnet-sdk/' + path.basename(path.dirname(framework.runtimeIdentifierGraphPath)) + '/' + f))
    }
    sources.push({ group: value.type === 'runtimepack' ? 'runtime' : 'NuGet', name, version,
      license: license + (value.type === 'runtimepack' ? ' (NuGet metadata) + Windows .NET Library terms' : ''),
      url: 'https://www.nuget.org/packages/' + name + '/' + version,
      repository: xml.match(/<repository\b[^>]*\burl="([^"]+)"/i)?.[1], commit: xml.match(/<repository\b[^>]*\bcommit="([^"]+)"/i)?.[1],
      authors: field('authors'), copyright: field('copyright'), contentHash: metadata.contentHash, integrity: 'sha512-' + integrity, files })
  }
  if (!runtime) throw Error('Expected self-contained runtime pack. Recheck the publish configuration.')
}

// These nupkgs declare SPDX licenses but omit standalone license files. Version-gate every fallback.
const supplemental = {
  'pdfsharp/6.2.4': 'PDFsharp',
  'microsoft.data.sqlite.core/10.0.5': 'EFCore',
  'pdfpig/0.1.16': 'Apache-2.0',
  'sqlitepclraw.core/2.1.11': 'Apache-2.0',
  'sqlitepclraw.provider.winsqlite3/2.1.11': 'Apache-2.0',
}
const texts = {
  "PDFsharp": {
    "source": "https://raw.githubusercontent.com/empira/PDFsharp/v6.2.4/LICENSE",
    "sha256": "3c648a5072bd7f7386ca28687780489a708a57ed75f13927bc16dd3e34af3bf7",
    "text": "﻿Copyright (c) 2001-2026 empira Software GmbH, Troisdorf (Cologne Area), Germany\n\nhttp://docs.pdfsharp.net\n\nMIT License\n\nPermission is hereby granted, free of charge, to any person obtaining a\ncopy of this software and associated documentation files (the \"Software\"),\nto deal in the Software without restriction, including without limitation\nthe rights to use, copy, modify, merge, publish, distribute, sublicense,\nand/or sell copies of the Software, and to permit persons to whom the\nSoftware is furnished to do so, subject to the following conditions:\n\nThe above copyright notice and this permission notice shall be included\nin all copies or substantial portions of the Software.\n\nTHE SOFTWARE IS PROVIDED \"AS IS\", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR\nIMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,\nFITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL\nTHE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER\nLIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING\nFROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER \nDEALINGS IN THE SOFTWARE.\n"
  },
  "EFCore": {
    "source": "https://raw.githubusercontent.com/dotnet/efcore/v10.0.5/LICENSE.txt",
    "sha256": "ae48df11a335dc1a615f4f938b69cba73bcf4485c4f97af49b38efb0f216353b",
    "text": "The MIT License (MIT)\n\nCopyright (c) .NET Foundation and Contributors\n\nAll rights reserved.\n\nPermission is hereby granted, free of charge, to any person obtaining a copy\nof this software and associated documentation files (the \"Software\"), to deal\nin the Software without restriction, including without limitation the rights\nto use, copy, modify, merge, publish, distribute, sublicense, and/or sell\ncopies of the Software, and to permit persons to whom the Software is\nfurnished to do so, subject to the following conditions:\n\nThe above copyright notice and this permission notice shall be included in all\ncopies or substantial portions of the Software.\n\nTHE SOFTWARE IS PROVIDED \"AS IS\", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR\nIMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,\nFITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE\nAUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER\nLIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,\nOUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE\nSOFTWARE."
  },
  "Apache-2.0": {
    "source": "https://www.apache.org/licenses/LICENSE-2.0.txt",
    "sha256": "cfc7749b96f63bd31c3c42b5c471bf756814053e847c10f3eb003417bc523d30",
    "text": "\n                                 Apache License\n                           Version 2.0, January 2004\n                        http://www.apache.org/licenses/\n\n   TERMS AND CONDITIONS FOR USE, REPRODUCTION, AND DISTRIBUTION\n\n   1. Definitions.\n\n      \"License\" shall mean the terms and conditions for use, reproduction,\n      and distribution as defined by Sections 1 through 9 of this document.\n\n      \"Licensor\" shall mean the copyright owner or entity authorized by\n      the copyright owner that is granting the License.\n\n      \"Legal Entity\" shall mean the union of the acting entity and all\n      other entities that control, are controlled by, or are under common\n      control with that entity. For the purposes of this definition,\n      \"control\" means (i) the power, direct or indirect, to cause the\n      direction or management of such entity, whether by contract or\n      otherwise, or (ii) ownership of fifty percent (50%) or more of the\n      outstanding shares, or (iii) beneficial ownership of such entity.\n\n      \"You\" (or \"Your\") shall mean an individual or Legal Entity\n      exercising permissions granted by this License.\n\n      \"Source\" form shall mean the preferred form for making modifications,\n      including but not limited to software source code, documentation\n      source, and configuration files.\n\n      \"Object\" form shall mean any form resulting from mechanical\n      transformation or translation of a Source form, including but\n      not limited to compiled object code, generated documentation,\n      and conversions to other media types.\n\n      \"Work\" shall mean the work of authorship, whether in Source or\n      Object form, made available under the License, as indicated by a\n      copyright notice that is included in or attached to the work\n      (an example is provided in the Appendix below).\n\n      \"Derivative Works\" shall mean any work, whether in Source or Object\n      form, that is based on (or derived from) the Work and for which the\n      editorial revisions, annotations, elaborations, or other modifications\n      represent, as a whole, an original work of authorship. For the purposes\n      of this License, Derivative Works shall not include works that remain\n      separable from, or merely link (or bind by name) to the interfaces of,\n      the Work and Derivative Works thereof.\n\n      \"Contribution\" shall mean any work of authorship, including\n      the original version of the Work and any modifications or additions\n      to that Work or Derivative Works thereof, that is intentionally\n      submitted to Licensor for inclusion in the Work by the copyright owner\n      or by an individual or Legal Entity authorized to submit on behalf of\n      the copyright owner. For the purposes of this definition, \"submitted\"\n      means any form of electronic, verbal, or written communication sent\n      to the Licensor or its representatives, including but not limited to\n      communication on electronic mailing lists, source code control systems,\n      and issue tracking systems that are managed by, or on behalf of, the\n      Licensor for the purpose of discussing and improving the Work, but\n      excluding communication that is conspicuously marked or otherwise\n      designated in writing by the copyright owner as \"Not a Contribution.\"\n\n      \"Contributor\" shall mean Licensor and any individual or Legal Entity\n      on behalf of whom a Contribution has been received by Licensor and\n      subsequently incorporated within the Work.\n\n   2. Grant of Copyright License. Subject to the terms and conditions of\n      this License, each Contributor hereby grants to You a perpetual,\n      worldwide, non-exclusive, no-charge, royalty-free, irrevocable\n      copyright license to reproduce, prepare Derivative Works of,\n      publicly display, publicly perform, sublicense, and distribute the\n      Work and such Derivative Works in Source or Object form.\n\n   3. Grant of Patent License. Subject to the terms and conditions of\n      this License, each Contributor hereby grants to You a perpetual,\n      worldwide, non-exclusive, no-charge, royalty-free, irrevocable\n      (except as stated in this section) patent license to make, have made,\n      use, offer to sell, sell, import, and otherwise transfer the Work,\n      where such license applies only to those patent claims licensable\n      by such Contributor that are necessarily infringed by their\n      Contribution(s) alone or by combination of their Contribution(s)\n      with the Work to which such Contribution(s) was submitted. If You\n      institute patent litigation against any entity (including a\n      cross-claim or counterclaim in a lawsuit) alleging that the Work\n      or a Contribution incorporated within the Work constitutes direct\n      or contributory patent infringement, then any patent licenses\n      granted to You under this License for that Work shall terminate\n      as of the date such litigation is filed.\n\n   4. Redistribution. You may reproduce and distribute copies of the\n      Work or Derivative Works thereof in any medium, with or without\n      modifications, and in Source or Object form, provided that You\n      meet the following conditions:\n\n      (a) You must give any other recipients of the Work or\n          Derivative Works a copy of this License; and\n\n      (b) You must cause any modified files to carry prominent notices\n          stating that You changed the files; and\n\n      (c) You must retain, in the Source form of any Derivative Works\n          that You distribute, all copyright, patent, trademark, and\n          attribution notices from the Source form of the Work,\n          excluding those notices that do not pertain to any part of\n          the Derivative Works; and\n\n      (d) If the Work includes a \"NOTICE\" text file as part of its\n          distribution, then any Derivative Works that You distribute must\n          include a readable copy of the attribution notices contained\n          within such NOTICE file, excluding those notices that do not\n          pertain to any part of the Derivative Works, in at least one\n          of the following places: within a NOTICE text file distributed\n          as part of the Derivative Works; within the Source form or\n          documentation, if provided along with the Derivative Works; or,\n          within a display generated by the Derivative Works, if and\n          wherever such third-party notices normally appear. The contents\n          of the NOTICE file are for informational purposes only and\n          do not modify the License. You may add Your own attribution\n          notices within Derivative Works that You distribute, alongside\n          or as an addendum to the NOTICE text from the Work, provided\n          that such additional attribution notices cannot be construed\n          as modifying the License.\n\n      You may add Your own copyright statement to Your modifications and\n      may provide additional or different license terms and conditions\n      for use, reproduction, or distribution of Your modifications, or\n      for any such Derivative Works as a whole, provided Your use,\n      reproduction, and distribution of the Work otherwise complies with\n      the conditions stated in this License.\n\n   5. Submission of Contributions. Unless You explicitly state otherwise,\n      any Contribution intentionally submitted for inclusion in the Work\n      by You to the Licensor shall be under the terms and conditions of\n      this License, without any additional terms or conditions.\n      Notwithstanding the above, nothing herein shall supersede or modify\n      the terms of any separate license agreement you may have executed\n      with Licensor regarding such Contributions.\n\n   6. Trademarks. This License does not grant permission to use the trade\n      names, trademarks, service marks, or product names of the Licensor,\n      except as required for reasonable and customary use in describing the\n      origin of the Work and reproducing the content of the NOTICE file.\n\n   7. Disclaimer of Warranty. Unless required by applicable law or\n      agreed to in writing, Licensor provides the Work (and each\n      Contributor provides its Contributions) on an \"AS IS\" BASIS,\n      WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or\n      implied, including, without limitation, any warranties or conditions\n      of TITLE, NON-INFRINGEMENT, MERCHANTABILITY, or FITNESS FOR A\n      PARTICULAR PURPOSE. You are solely responsible for determining the\n      appropriateness of using or redistributing the Work and assume any\n      risks associated with Your exercise of permissions under this License.\n\n   8. Limitation of Liability. In no event and under no legal theory,\n      whether in tort (including negligence), contract, or otherwise,\n      unless required by applicable law (such as deliberate and grossly\n      negligent acts) or agreed to in writing, shall any Contributor be\n      liable to You for damages, including any direct, indirect, special,\n      incidental, or consequential damages of any character arising as a\n      result of this License or out of the use or inability to use the\n      Work (including but not limited to damages for loss of goodwill,\n      work stoppage, computer failure or malfunction, or any and all\n      other commercial damages or losses), even if such Contributor\n      has been advised of the possibility of such damages.\n\n   9. Accepting Warranty or Additional Liability. While redistributing\n      the Work or Derivative Works thereof, You may choose to offer,\n      and charge a fee for, acceptance of support, warranty, indemnity,\n      or other liability obligations and/or rights consistent with this\n      License. However, in accepting such obligations, You may act only\n      on Your own behalf and on Your sole responsibility, not on behalf\n      of any other Contributor, and only if You agree to indemnify,\n      defend, and hold each Contributor harmless for any liability\n      incurred by, or claims asserted against, such Contributor by reason\n      of your accepting any such warranty or additional liability.\n\n   END OF TERMS AND CONDITIONS\n\n   APPENDIX: How to apply the Apache License to your work.\n\n      To apply the Apache License to your work, attach the following\n      boilerplate notice, with the fields enclosed by brackets \"[]\"\n      replaced with your own identifying information. (Don't include\n      the brackets!)  The text should be enclosed in the appropriate\n      comment syntax for the file format. We also recommend that a\n      file or class name and description of purpose be included on the\n      same \"printed page\" as the copyright notice for easier\n      identification within third-party archives.\n\n   Copyright [yyyy] [name of copyright owner]\n\n   Licensed under the Apache License, Version 2.0 (the \"License\");\n   you may not use this file except in compliance with the License.\n   You may obtain a copy of the License at\n\n       http://www.apache.org/licenses/LICENSE-2.0\n\n   Unless required by applicable law or agreed to in writing, software\n   distributed under the License is distributed on an \"AS IS\" BASIS,\n   WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.\n   See the License for the specific language governing permissions and\n   limitations under the License.\n"
  }
}

npm()
nuget()
const details = sources.flatMap(s => [
  '[' + s.group + '] ' + s.name + ' ' + s.version + '  |  ' + s.license,
  s.url, ...(s.copyright ? [s.copyright] : []), 'Texts: ' + s.files.join(', '), ''
])
payloads.set('INDEX.txt', Buffer.from('\uFEFFOfficeFlow • Third-party notices\r\n\r\n' + details.join('\r\n')))
payloads.set('index.json', Buffer.from(JSON.stringify({ sources, documents }, null, 2) + '\n'))
payloads.set('README.md', fs.readFileSync(local('THIRD_PARTY.md')))
fs.mkdirSync(out, { recursive: true })
if (fs.lstatSync(out).isSymbolicLink()) throw Error('Output must be a regular directory')
for (const [file, data] of payloads) {
  const target = path.join(out, file)
  const existing = fs.lstatSync(target, { throwIfNoEntry: false })
  if (existing && (!existing.isFile() || existing.nlink !== 1)) throw Error('Refusing to overwrite linked path: ' + file)
  fs.writeFileSync(target, data)
}
console.log('Notices: ' + sources.length + ' records, ' + Object.keys(documents).length + ' text references -> ' + out)
