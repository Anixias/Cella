#Requires -Version 7
param(
	[Parameter(Mandatory)] [string] $Site,
	[string[]] $Tags = @(),
	[string] $Work = (Join-Path ([IO.Path]::GetTempPath()) 'celvi-launchers')
)

. "$PSScriptRoot/Release.Common.ps1"

$indexPath = (Resolve-Path (Join-Path $Site 'index.json')).Path
$index = Get-Content -Raw $indexPath | ConvertFrom-Json -AsHashtable
$latest = $index.versions.Keys | Where-Object { ConvertTo-PlainVersion $_ } | Sort-Object { [version]$_ } |
	Select-Object -Last 1
$asset = Get-LauncherAsset -HostName (Get-HostName)
$failed = @()
foreach ($tag in $Tags) {
	$folder = Join-Path $Work $tag.Replace('/', '-')
	New-Item -ItemType Directory -Force "$folder/home" | Out-Null
	gh release download $tag --pattern $asset --dir $folder --clobber
	$launcher = Join-Path $folder $asset
	if ($IsLinux) {
		chmod +x $launcher
	}

	$env:CELVI_HOME = Join-Path $folder 'home'
	$env:CELVI_INDEX_URL = ([Uri]$indexPath).AbsoluteUri
	$listed = & $launcher list 2>&1
	if ($LASTEXITCODE -ne 0 -or ($latest -and -not ($listed -match [regex]::Escape("$latest (latest)")))) {
		Write-Host "::error::The launcher from $tag can't read the new download list:`n$($listed -join "`n")"
		$failed += $tag
	}
	else {
		Write-Host "The launcher from $tag reads the new download list"
	}
}

if ($failed) {
	exit 1
}
