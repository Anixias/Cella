#Requires -Version 7
param(
	[Parameter(Mandatory)] [string] $Output,
	[ValidateSet('celvi', 'launcher', 'bind')] [string[]] $Pieces = @('celvi', 'launcher', 'bind'),
	[switch] $Release,
	[string] $Reads = '',
	[string] $Work = (Join-Path ([IO.Path]::GetTempPath()) 'celvi-version')
)

. "$PSScriptRoot/Release.Common.ps1"

$hostName = Get-HostName
$executable = $Hosts[$hostName].Executable
$properties = if ($Release) { @('-p:CelviRelease=true') } else { @() }
$sources = Join-Path $Repository 'src/csharp'
$notices = 'LICENSE', 'NOTICE', 'THIRD-PARTY-NOTICES.md' | ForEach-Object { Join-Path $Repository $_ }

function Get-BuildVersion {
	param([Parameter(Mandatory)] [string] $Piece)

	$version = Get-PieceVersion -Piece $Piece
	if ($Release) { $version } else { "$version+dev" }
}

function New-Folder {
	param([Parameter(Mandatory)] [string] $Path)

	if (Test-Path $Path) {
		Remove-Item -Recurse -Force $Path
	}

	New-Item -ItemType Directory -Force $Path | Out-Null
	$Path
}

function Publish-Project {
	param([Parameter(Mandatory)] [string] $Project, [Parameter(Mandatory)] [string] $Destination, [string[]] $Extra = @())

	dotnet publish (Join-Path $sources $Project) -c Release -r $hostName -o $Destination @Extra @properties
	if ($LASTEXITCODE -ne 0) {
		throw "Publishing $Project failed"
	}
}

if ($Pieces -contains 'celvi') {
	$version = Get-BuildVersion -Piece celvi
	$staging = New-Folder (Join-Path $Work "celvi-$version-$hostName")
	foreach ($project in 'Celvi.Compiler', 'Celvi.LanguageServer') {
		Publish-Project -Project $project -Destination $staging -Extra '--self-contained', '-p:CelviComponentLayout=true'
	}

	$components = Get-ComponentVersions
	$installed = [ordered]@{ llvm = $components.llvm[$hostName]; toolchains = $components.toolchains }
	if ($Reads) {
		$installed.reads = $Reads
	}

	$installed | ConvertTo-Json | Set-Content (Join-Path $staging 'components.json')
	Copy-Item $notices $staging
	New-Archive -Directory $staging -Path (Join-Path $Output (Get-VersionAsset -Version $version -HostName $hostName))
	Write-Host "Built Celvi $version for $hostName"
}

$installer = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer'
if ($IsWindows -and -not (Get-Command vswhere -ErrorAction SilentlyContinue) -and (Test-Path $installer)) {
	$env:PATH = "$installer;$env:PATH"
}

if ($Pieces -contains 'launcher') {
	$published = New-Folder (Join-Path $Work "launcher-$hostName")
	Publish-Project -Project 'Celvi.Launcher' -Destination $published
	Copy-Item (Join-Path $published "celvi$executable") (Join-Path $Output (Get-LauncherAsset -HostName $hostName))
	Write-Host "Built the launcher $(Get-BuildVersion -Piece launcher) for $hostName"
}

if ($Pieces -contains 'bind') {
	$version = Get-BuildVersion -Piece bind
	$published = New-Folder (Join-Path $Work "bind-$hostName")
	Publish-Project -Project 'Celvi.Bindings' -Destination $published -Extra '-p:CelviComponentLayout=true'
	$staging = New-Folder (Join-Path $Work "celvi-bind-$version-$hostName")
	Copy-Item (Join-Path $published "celvi-bind$executable"), (Join-Path $published 'headers') $staging -Recurse
	Copy-Item $notices $staging
	New-Archive -Directory $staging -Path (Join-Path $Output (Get-BindAsset -Version $version -HostName $hostName))
	Write-Host "Built celvi bind $version for $hostName"
}
