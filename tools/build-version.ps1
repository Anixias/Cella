#Requires -Version 7
param(
	[Parameter(Mandatory)] [string] $Output,
	[string] $Work = (Join-Path ([IO.Path]::GetTempPath()) 'celvi-version')
)

. "$PSScriptRoot/Release.Common.ps1"

$version = Get-CelviVersion
$hostName = Get-HostName
$staging = Join-Path $Work "celvi-$version-$hostName"
$launcher = Join-Path $Work "launcher-$hostName"
foreach ($folder in $staging, $launcher) {
	if (Test-Path $folder) {
		Remove-Item -Recurse -Force $folder
	}
}

$sources = Join-Path $Repository 'src/csharp'
foreach ($project in 'Celvi.Compiler', 'Celvi.LanguageServer', 'Celvi.Bindings') {
	dotnet publish (Join-Path $sources $project) -c Release -r $hostName --self-contained `
		-p:CelviComponentLayout=true -o $staging
	if ($LASTEXITCODE -ne 0) {
		throw "Publishing $project failed"
	}
}

$components = Get-ComponentVersions
[ordered]@{ llvm = $components.llvm[$hostName]; toolchains = $components.toolchains } | ConvertTo-Json |
	Set-Content (Join-Path $staging 'components.json')
Copy-Item (Join-Path $Repository 'LICENSE'), (Join-Path $Repository 'NOTICE'),
	(Join-Path $Repository 'THIRD-PARTY-NOTICES.md') $staging
New-Archive -Directory $staging -Path (Join-Path $Output (Get-VersionAsset -Version $version -HostName $hostName))

$installer = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer'
if ($IsWindows -and -not (Get-Command vswhere -ErrorAction SilentlyContinue) -and (Test-Path $installer)) {
	$env:PATH = "$installer;$env:PATH"
}

dotnet publish (Join-Path $sources 'Celvi.Launcher') -c Release -r $hostName -o $launcher
if ($LASTEXITCODE -ne 0) {
	throw 'Publishing the launcher failed'
}

$executable = if ($IsWindows) { 'celvi.exe' } else { 'celvi' }
Copy-Item (Join-Path $launcher $executable) (Join-Path $Output (Get-LauncherAsset -HostName $hostName))
Write-Host "Built Celvi $version for $hostName in $Output"
