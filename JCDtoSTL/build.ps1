param([switch]$QA, [string]$OutputPath)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$env:TEMP=$env:TMP=Join-Path $PSScriptRoot '草稿'
[IO.Directory]::CreateDirectory($env:TEMP) | Out-Null
$output = if ($QA) { Join-Path $PSScriptRoot '草稿/Encrust接入/验证构建/JCDtoSTL.exe' } else { Join-Path $PSScriptRoot 'JCDtoSTL.exe' }
if($OutputPath){$output=[IO.Path]::GetFullPath($OutputPath)}
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($output)) | Out-Null
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$legacy = @('Slicer.cs', 'SliceDialog.cs', 'SlicePanel.cs', 'PrintWorkbench.cs')
$sources = Get-ChildItem (Join-Path $PSScriptRoot 'src') -Filter '*.cs' | Where-Object Name -notin $legacy | ForEach-Object FullName
$kernelDir = Join-Path $PSScriptRoot ('草稿/转换构建/' + [Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($kernelDir) | Out-Null
$kernel = Join-Path $kernelDir 'conversion.bin'
$python = Join-Path $PSScriptRoot '../runtime/python.exe'
$compile = @'
import marshal, sys
from pathlib import Path
if sys.version_info[:2] != (3,12): raise RuntimeError('Python 3.12 required')
code = ''.join(Path('src', name).read_text(encoding='utf-8-sig')+'\n' for name in ('ring.py','reduce.py','csg.py'))
Path(sys.argv[1]).write_bytes(marshal.dumps(compile(code, '<conversion>', 'exec')))
'@
$compile | & $python -I -B - $kernel
if ($LASTEXITCODE -ne 0) { throw 'Python kernel compilation failed' }
$options = @('/nologo', '/r:System.Security.dll', '/platform:x64', '/optimize+', '/target:winexe', "/out:$output", '/win32icon:src/Jcd.ico',
    '/resource:src/runtime.sha256,runtime.sha256', '/resource:src/zh.version,JCD.Encrust.zh.0.12.0', '/resource:src/Zehong.jpg,Zehong.jpg', '/resource:src/WechatQR.png,WechatQR.png', "/resource:$kernel,conversion.bin")
& $compiler @options @sources
if ($LASTEXITCODE -ne 0) { throw "编译失败：$LASTEXITCODE" }
Write-Host "编译完成：$output"


