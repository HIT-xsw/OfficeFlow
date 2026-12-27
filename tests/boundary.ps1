#Requires -Version 7.3
# Synthetic files only. No ACL changes, no installations, no network, no disk-filling test.
param(
    [string]$Engine,
    [string]$Scratch = [IO.Path]::GetTempPath(),
    [string]$Desktop,
    [switch]$SkipNotice,
    [switch]$SkipWorkflowExport
)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
$repo=Split-Path -Parent $PSScriptRoot
if (!$Engine) { $Engine=Join-Path $repo 'bin/engine/OfficeFlow.Engine.exe' }
$Engine=(Get-Item -LiteralPath $Engine).FullName
if (!$Desktop) {
    $nearby=[IO.Path]::GetFullPath((Join-Path (Split-Path -Parent $Engine) '../../desktop'))
    $Desktop=if (Test-Path -LiteralPath "$nearby/runner.cjs") {$nearby} else {Join-Path $repo 'desktop'}
}
$Desktop=(Get-Item -LiteralPath $Desktop).FullName
$root=[IO.Directory]::CreateDirectory((Join-Path $Scratch ('边界 验收-'+[guid]::NewGuid().ToString('N')))).FullName
$state=Join-Path $root '合成任务'
$report=Join-Path $root 'results.json'
$checks=[Collections.Generic.List[string]]::new()
$OutputEncoding=[Text.UTF8Encoding]::new($false)
Write-Host "Engine $Engine"
Write-Host "Runner $Desktop"
Write-Host "Synthetic data $root"
function Assert-Result([bool]$Condition,[string]$Description) {
    if (!$Condition) {throw $Description}
}
function Record-Pass([string]$Text) {
    $checks.Add($Text)
    Write-Host "PASS $Text"
}
function Invoke-Request([hashtable]$Request,[switch]$ExpectError) {
    $psi=[Diagnostics.ProcessStartInfo]::new($Engine)
    $psi.ArgumentList.Add($state)
    $psi.UseShellExecute=$false
    $psi.CreateNoWindow=$true
    $psi.RedirectStandardInput=$psi.RedirectStandardOutput=$psi.RedirectStandardError=$true
    $psi.StandardOutputEncoding=$psi.StandardInputEncoding=$psi.StandardErrorEncoding=$OutputEncoding
    foreach ($key in 'OFFICEFLOW_TEST_MODE','OFFICEFLOW_TEST_CRASH','OFFICEFLOW_CONTROL') {
        $null=$psi.Environment.Remove($key)
    }
    $proc=[Diagnostics.Process]::Start($psi)
    try {
        $stdout=$proc.StandardOutput.ReadToEndAsync()
        $stderr=$proc.StandardError.ReadToEndAsync()
        $proc.StandardInput.WriteLine(($Request|ConvertTo-Json -Compress -Depth 12))
        $proc.StandardInput.Close()
        if (!$proc.WaitForExit(90000)) { $proc.Kill($true); throw "Engine timeout $($Request.op)" }
        if ($proc.ExitCode) { throw ($stderr.GetAwaiter().GetResult()) }
        $reply=($stdout.GetAwaiter().GetResult() | ConvertFrom-Json -Depth 30)
        if ($ExpectError) { Assert-Result (!$reply.ok -and !!$reply.error) "Expected an explicit error for $($Request.op)"; return $reply.error }
        if (!$reply.ok) { throw $reply.error }
        return $reply.result
    } finally { $proc.Dispose() }
}
function Save-Fixture([string]$Name,[string]$Text) {
    $file=Join-Path $root $Name
    [IO.File]::WriteAllText($file,$Text,[Text.UTF8Encoding]::new($true))
    $file
}
function Copy-Request([string]$Group,[string[]]$Paths) {
    @{op='run';action='rename';files=$Paths;options=@{prefix='档案'};output=(Join-Path $root $Group)}
}
function File-Digest([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash }
$one=Save-Fixture '甲 001.txt' '第一组数据'
$two=Save-Fixture '乙 002.txt' '第二组数据'
$initial=@((File-Digest $one),(File-Digest $two))
$readOnlyTarget=$null
try {
    $a=Copy-Request '只读源' @($one,$two)
    [IO.File]::SetAttributes($one,[IO.FileAttributes]::ReadOnly)
    $first=Invoke-Request $a
    Assert-Result ($first.status -eq 'done' -and $first.added -eq 2) 'Read-only input did not produce both copies'
    $manual=Join-Path $a.output '档案001.txt'
    $intact=Join-Path $a.output '档案002.txt'
    [IO.File]::WriteAllText($manual,'手改版本')
    $modified=File-Digest $manual
    $planned=Invoke-Request @{op='previewUndo';id=$first.id}
    Assert-Result ($planned.kept -contains '档案001.txt' -and $planned.files -contains '档案002.txt') 'Undo preview did not separate modified files'
    $undo=Invoke-Request @{op='undo';id=$first.id}
    $recycled=Join-Path $a.output ".officeflow-undo/$($first.id)/档案002.txt"
    Assert-Result ($undo.kept -contains '档案001.txt' -and (File-Digest $manual) -eq $modified -and !(Test-Path -LiteralPath $intact) -and (File-Digest $recycled) -eq $initial[1]) 'Undo removed user changes or misplaced the intact file'
    Record-Pass 'Read-only input, edited output, preview and selective undo after process restart'

    $req=Copy-Request '第二份已被占用' @($one,$two)
    $null=[IO.Directory]::CreateDirectory($req.output)
    $readOnlyTarget=Join-Path $req.output '档案002.txt'
    [IO.File]::WriteAllText($readOnlyTarget,'既有的另一份内容')
    $existing=File-Digest $readOnlyTarget
    $lock=[IO.File]::Open($readOnlyTarget,'Open','Read','None')
    try { $lockError=Invoke-Request $req -ExpectError } finally { $lock.Dispose() }
    $failed=@(Invoke-Request @{op='history'}) | Where-Object output -eq $req.output | Select-Object -First 1
    Assert-Result ($failed.status -eq 'failed' -and $failed.added -eq 1 -and $failed.items[1].state -eq 'review' -and !$failed.items[1].file) 'Partial write history incorrectly counted a locked output'
    Assert-Result ((File-Digest $readOnlyTarget) -eq $existing -and (File-Digest (Join-Path $req.output '档案001.txt')) -eq $initial[0]) 'Locked destination or completed output changed'
    Write-Host "Observed lock message: $lockError"
    [IO.File]::SetAttributes($readOnlyTarget,[IO.FileAttributes]::ReadOnly)
    $retry=Invoke-Request $req
    Assert-Result ($retry.status -eq 'review' -and $retry.added -eq 0 -and $retry.reused -eq 1 -and $retry.items[1].state -eq 'review' -and (File-Digest $readOnlyTarget) -eq $existing) 'Existing read-only destination was counted or changed'
    $preview=Invoke-Request @{op='previewUndo';id=$failed.id}
    Assert-Result ($preview.kept -contains '档案001.txt') 'Later reuse was not protected from undo'
    $other=Copy-Request '换目录 继续' @($one,$two)
    $done=Invoke-Request $other
    Assert-Result ($done.added -eq 2 -and $done.status -eq 'done' -and (File-Digest (Join-Path $other.output '档案002.txt')) -eq $initial[1]) 'Alternate output failed'
    Record-Pass 'Locked second destination, interrupted write count, immutable conflict, shared-result undo guard and alternate directory'

    if (!$SkipNotice) {
        $list=Save-Fixture '合成名单.csv' ("编号,姓名,地点"+[Environment]::NewLine+"003,虚构人员,")
        $before=File-Digest $list
        $notice=@{op='run';action='notice';files=@($list);output=(Join-Path $root '模板甲');options=@{engine='builtin';templateText='甲班 {{姓名}} 在 {{地点}} 集合'}}
        $draft=Invoke-Request $notice
        $rowId=$draft.items[0].rowId
        Assert-Result ($draft.added -eq 0 -and !!$rowId -and $draft.items[0].missing -contains '地点') 'Missing field did not stop generation'
        $notice.options.rowEdits=@{}
        $notice.options.rowEdits[$rowId]=@{'地点'='甲栋合成教室'}
        $ready=Invoke-Request $notice
        Assert-Result ($ready.status -eq 'done' -and $ready.added -eq 1) 'Correction did not apply to original template'
        $notice.output=Join-Path $root '模板乙'
        $notice.options.templateText='乙班 {{姓名}} 在 {{地点}} 集合'
        $otherDraft=Invoke-Request $notice
        Assert-Result ($otherDraft.status -eq 'review' -and $otherDraft.added -eq 0 -and $otherDraft.items[0].rowId -ne $rowId -and $otherDraft.items[0].missing -contains '地点' -and (File-Digest $list) -eq $before) 'Correction leaked into a different template'
        $eventJson=Invoke-Request @{op='events';id=$ready.id} | ConvertTo-Json -Depth 8 -Compress
        Assert-Result (!$eventJson.Contains('甲栋合成教室') -and !$eventJson.Contains($root)) 'Diagnostic events include field data or paths'
        $null=Invoke-Request @{op='forget';id=$ready.id}
        $null=Invoke-Request @{op='resume';id=$ready.id} -ExpectError
        Assert-Result (Test-Path -LiteralPath (Join-Path $ready.output $ready.items[0].file)) 'Forget removed the final output'
        Record-Pass 'Manual correction isolated across notice templates, diagnostic events and forgotten snapshot'

        $demo=Invoke-Request @{op='example';action='notice'}
        $revised=Join-Path $root '待接受修订.docx'
        [IO.File]::Copy($demo.template,$revised)
        $archive=[IO.Compression.ZipFile]::Open($revised,[IO.Compression.ZipArchiveMode]::Update)
        try {
            $part=$archive.GetEntry('word/document.xml').Open()
            try {
                $xml=[Xml.XmlDocument]::new()
                $xml.Load($part)
                $ns=$xml.DocumentElement.NamespaceURI
                $p=$xml.GetElementsByTagName('p',$ns)[0]
                $revision=$xml.CreateElement('w','ins',$ns)
                $null=$revision.SetAttribute('id',$ns,'77')
                $null=$revision.SetAttribute('author',$ns,'模拟修订者')
                $run=$xml.CreateElement('w','r',$ns)
                $text=$xml.CreateElement('w','t',$ns)
                $text.InnerText='合成修订内容'
                $null=$run.AppendChild($text)
                $null=$revision.AppendChild($run)
                $null=$p.AppendChild($revision)
                $part.Position=0
                $part.SetLength(0)
                $xml.Save($part)
            } finally { $part.Dispose() }
        } finally { $archive.Dispose() }
        $notice=@{op='run';action='notice';files=$demo.files;template=$revised;output=(Join-Path $root '修订检查');options=@{engine='builtin'}}
        $digest=File-Digest $revised
        $revisionError=Invoke-Request $notice -ExpectError
        Assert-Result ($revisionError -match '修订' -and !(Get-ChildItem -LiteralPath $notice.output -File -Recurse) -and (File-Digest $revised) -eq $digest) 'Revised DOCX was not blocked'
        Record-Pass 'Synthetic tracked insertion detected before delivery'
    }

    # An injected error at the engine-call boundary exercises the runner, never the Windows file system.
    # The first step and both retry steps use the real engine and the same journal.
    $nodeCheck=@'
const path=require('node:path'), fs=require('node:fs'), assert=require('node:assert/strict')
const {spawnSync}=require('node:child_process')
const [desktop,engine,root,state,input]=process.argv.slice(1)
const runner=require(path.join(desktop,'runner.cjs'))
const {Components,packs,verify}=require(path.join(desktop,'components.cjs'))
function call(task) {
  const reply=spawnSync(engine,[state],{input:JSON.stringify(task)+'\n',encoding:'utf8',windowsHide:true,timeout:90000,
    env:{...process.env,OFFICEFLOW_TEST_CRASH:'',OFFICEFLOW_TEST_MODE:'',OFFICEFLOW_CONTROL:''}})
  assert.equal(reply.status,0)
  const msg=JSON.parse(reply.stdout)
  assert(msg.ok,msg.error)
  return msg.result
}
async function run(){
  const base=path.dirname(desktop)
  const components=new Components(base,path.join(root,'local-config'))
  const shipped=components.list().filter(x=>x.shipped)
  for(const pack of shipped)for(const [name,sum] of packs[pack.id].files)
    await verify(path.join(base,'packs',name),sum)
  if(fs.existsSync(path.join(base,'dist/licenses/components.json'))){
    const expected=JSON.parse(fs.readFileSync(path.join(base,'dist/licenses/components.json'),'utf8'))
    assert.equal(components.edition(),expected.edition==='full'?'完整离线版':'轻量版')
    assert.deepEqual(expected.packs,packs)
    assert.equal(shipped.length,expected.edition==='full'?2:0)
  }
  const check=path.join(root,'wrong-model.bin')
  fs.writeFileSync(check,'fixture',{flag:'wx'})
  await assert.rejects(verify(check,packs.ocr.files[0][1]),/校验/)
  console.log('PASS local component declarations and shipped hashes, mismatch rejection. Shipped sets: '+shipped.length)
  // Simulate an incomplete copy in scratch. Never install, load, or execute these empty files.
  const emptyBase=path.join(root,'empty-component-fixture')
  fs.mkdirSync(path.join(emptyBase,'packs'),{recursive:true})
  for(const [name] of packs.ocr.files)fs.writeFileSync(path.join(emptyBase,'packs',name),'',{flag:'wx'})
  const incomplete=new Components(emptyBase,path.join(root,'empty-config')).list().find(p=>p.id==='ocr')
  console.log('OBSERVE zero-byte OCR fixture. Listed ready: '+incomplete.ready+' (no component started)')

  // A pre-existing ordinary file prevents creation of the second step's folder.
  // No test hooks here: the runner invokes the shipped engine at both steps.
  const blocked=path.join(root,'folder-conflict')
  fs.mkdirSync(blocked)
  const occupied=path.join(blocked,'02-'+runner.tools.zip.title)
  fs.writeFileSync(occupied,'previous work',{flag:'wx'})
  const settings={action:'rename',files:[input],output:blocked,options:{prefix:'副本'},pipeline:[{action:'zip',options:{}}]}
  let failure=''
  try { await runner.execute(settings,async task=>call(task),()=>{},()=>false) }
  catch(error) { failure=error.message }
  assert(failure)
  assert.equal(fs.readFileSync(occupied,'utf8'),'previous work')
  const steps=call({op:'history'}).filter(job=>job.output.startsWith(blocked))
  assert.equal(incomplete.ready,false)
  assert(steps.some(job=>job.action==='zip'&&job.status==='failed'))
  const completed=steps.find(job=>job.action==='rename')
  assert(completed&&completed.added===1)
  assert(!steps.some(job=>job.action==='zip'&&job.status==='done'))
  const restored=call({op:'resume',id:completed.id})
  assert.equal(restored.recipe.pipeline[0].action,'zip')
  const rerun=await runner.execute({...restored.recipe,output:blocked+'-retry'},async task=>call(task),()=>{},()=>false)
  assert.equal(rerun.status,'done')
  assert.equal(rerun.steps.length,2)
  const observations={shipped:shipped.map(p=>p.id),incompleteOcrListedReady:incomplete.ready,
    interruptedWorkflow:steps.map(({action,status,phase})=>({action,status,phase}))}
  fs.writeFileSync(path.join(root,'observations.json'),JSON.stringify(observations,null,2),{flag:'wx'})
  console.log('PASS real destination conflict and restored recipe. History: '+JSON.stringify(observations.interruptedWorkflow))
  for(const code of ['ENOSPC','EROFS']){
    const start=path.join(root,'injected-'+code)
    const config={action:'rename',files:[input],output:start,options:{prefix:'副本'},pipeline:[{action:'zip',options:{}}]}
    const saved=[]
    await assert.rejects(runner.execute(config,async task=>{
      if(task.action==='zip')throw Object.assign(new Error('synthetic: '+code),{code,path:task.output})
      const result=call(task)
      saved.push(result)
      return result
    },()=>{},()=>false),err=>err.code===code&&err.path.startsWith(start))
    assert.equal(saved.length,1)
    assert.equal(saved[0].added,1)
    const partial=path.join(saved[0].output,saved[0].items[0].file)
    assert.deepEqual(fs.readFileSync(partial),fs.readFileSync(input))
    const history=call({op:'history'}).filter(job=>job.output.startsWith(start))
    assert.equal(history.length,1)
    assert.equal(history[0].action,'rename')
    const retry=await runner.execute({...config,output:start+'-retry'},async task=>call(task),()=>{},()=>false)
    assert.equal(retry.status,'done')
    assert.equal(retry.steps.length,2)
    const written=retry.items.find(item=>item.file&&item.state==='done')
    assert(written)
    const packed=fs.statSync(path.join(retry.output,written.file))
    assert(packed.isFile()&&packed.size>0)
    console.log('PASS simulated runner '+code+' rejection, existing first step and real two-step retry')
  }
}
run().catch(err=>{console.error(err);process.exitCode=1})
'@
    node -e $nodeCheck $Desktop $Engine $root $state $one
    Record-Pass 'Local component metadata and checksum verification, ENOSPC and EROFS callback simulations only'
    if (!$SkipWorkflowExport) {
        # Use the checkout's public bundle builder with local dependencies; never attach user files.
        $shareCheck=@'
import assert from 'node:assert/strict'
import {unzipSync} from 'fflate'
import api from './templates/source-api.mjs'
import fs from 'node:fs'
import path from 'node:path'
const root=process.argv[1]
const workflow=api.preset('notice')
workflow.settings.column='自定义列'
workflow.settings.op='eq'
const runtime={column:'单位专用列771',value:'合成值031',amount:''}
const options=api.compile(workflow,runtime)
assert.equal(options.rowFilter.value,runtime.value)
const bytes=await api.buildPackage(workflow)
const files=unzipSync(bytes)
assert.deepEqual(Object.keys(files).sort(),['layout.json','manifest.json','workflow.json'])
for(const part of Object.values(files)){
  const raw=Buffer.from(part).toString('utf8')
  for(const sensitive of [root,runtime.column,runtime.value,'rowEdits','requestId','inputVersion','batches.sqlite'])
    assert(!raw.includes(sensitive),'Unexpected runtime data in exported workflow')
}
const restored=await api.openPackage(bytes)
assert.equal(api.inspect(restored,api.emptyBindings).step,'branch')
fs.writeFileSync(path.join(root,'shared.officeflow.zip'),bytes,{flag:'wx'})
'@
        Push-Location -LiteralPath $repo
        try { node --input-type=module -e $shareCheck $root }
        finally { Pop-Location }
        Record-Pass 'Source workflow ZIP contains only manifest, layout and workflow, and requires fresh runtime bindings'
    }
    Assert-Result ((File-Digest $one) -eq $initial[0] -and (File-Digest $two) -eq $initial[1]) 'Original fixture changed'
    Record-Pass 'Original input SHA-256 values unchanged'
    $observed=Get-Content -LiteralPath (Join-Path $root 'observations.json') -Raw | ConvertFrom-Json
    [ordered]@{Engine=$Engine;Desktop=$Desktop;SkipNotice=[bool]$SkipNotice;SkipWorkflowExport=[bool]$SkipWorkflowExport;
        WorkerHash=(File-Digest (Join-Path (Split-Path -Parent $Engine) 'OfficeFlow.Engine.dll'));RunnerHash=(File-Digest (Join-Path $Desktop 'runner.cjs'));
        ComponentHash=(File-Digest (Join-Path $Desktop 'components.cjs'));Checks=$checks;Observed=$observed;
        PhysicalDiskFull=$false;DeniedDirectoryAcl=$false;InstalledComponents=$false} |
        ConvertTo-Json -Depth 7 | Set-Content -LiteralPath $report -Encoding utf8
    Write-Host "Evidence $report"
} finally {
    foreach ($file in @($one,$readOnlyTarget)) {
        if ($file -and (Test-Path -LiteralPath $file)) { [IO.File]::SetAttributes($file,[IO.FileAttributes]::Normal) }
    }
}
