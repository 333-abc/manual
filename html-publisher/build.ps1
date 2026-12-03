param([string]$Output = (Join-Path $PSScriptRoot '..\..\HTML文库发布器.exe'))
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$assets = Join-Path $PSScriptRoot '..\html-library\assets'
& $compiler /nologo /utf8output /target:winexe /platform:anycpu /optimize+ /debug- "/out:$Output" "/win32icon:$assets\logo.ico" "/resource:$assets\logo.png,Publisher.Logo" /reference:System.Net.Http.dll /reference:System.Web.Extensions.dll /reference:System.Security.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll (Join-Path $PSScriptRoot 'Settings.cs') (Join-Path $PSScriptRoot 'GitHubClient.cs') (Join-Path $PSScriptRoot 'Program.cs')
if ($LASTEXITCODE -ne 0) { throw '发布器编译失败' }
Get-Item -LiteralPath $Output | Select-Object FullName,Length
