#Requires -Version 7
param(
	[string] $Work = (Join-Path ([IO.Path]::GetTempPath()) 'celvi-install-dev')
)

. "$PSScriptRoot/Release.Common.ps1"

$version = "$(Get-CelviVersion)+dev"

$hostName = Get-HostName
$celviHome = Get-CelviHome
$versionDirectory = Join-Path $celviHome $version
$launcherPath = Join-Path $celviHome "celvi$($Hosts[$hostName].Executable)"
$output = Join-Path $Work 'dist'

& "$PSScriptRoot/build-version.ps1" -Output $output -Work (Join-Path $Work 'build')
& "$PSScriptRoot/fetch-components.ps1" -Output $celviHome -Work (Join-Path $Work 'components')

$running = Get-Process | Where-Object {
	$_.Path -and $_.Path.StartsWith($versionDirectory + [IO.Path]::DirectorySeparatorChar,
		[StringComparison]::OrdinalIgnoreCase)
}

foreach ($process in $running) {
	Write-Host "Stopping $($process.ProcessName) ($($process.Id)), which runs from $versionDirectory"
	Stop-Process -Id $process.Id -Force
	$process.WaitForExit()
}

Expand-Asset -Path (Join-Path $output (Get-VersionAsset -Version $version -HostName $hostName)) `
	-Destination $versionDirectory
Write-Host "Installed Celvi $version into $versionDirectory"

$bindVersion = "$(Get-PieceVersion -Piece bind)+dev"
$bindHome = Join-Path $celviHome 'bind'
if (Test-Path $bindHome) {
	Remove-Item -Recurse -Force $bindHome
}

Expand-Asset -Path (Join-Path $output (Get-BindAsset -Version $bindVersion -HostName $hostName)) `
	-Destination (Join-Path $bindHome $bindVersion)
Write-Host "Installed celvi bind $bindVersion"

if (Test-Path $launcherPath) {
	Move-Item -Force $launcherPath "$launcherPath.old"
}

Copy-Item (Join-Path $output (Get-LauncherAsset -HostName $hostName)) $launcherPath
if (-not $IsWindows) {
	chmod +x $launcherPath
}

Write-Host "Installed the launcher as $launcherPath"
& $launcherPath self install
if ($LASTEXITCODE -ne 0) {
	throw 'Registering the launcher failed'
}
