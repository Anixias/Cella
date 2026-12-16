#Requires -Version 7
param(
	[Parameter(Mandatory)] [string] $Manifests,
	[Parameter(Mandatory)] [string] $Site
)

. "$PSScriptRoot/Release.Common.ps1"

$all = @(Get-ChildItem $Manifests -Recurse -Filter 'manifest.json' -ErrorAction SilentlyContinue |
	ForEach-Object { Get-Content -Raw $_.FullName | ConvertFrom-Json -AsHashtable } |
	Where-Object { ConvertTo-PlainVersion $_.version } |
	Sort-Object { [version]$_.version } -Descending)

function Select-Newest {
	param([Parameter(Mandatory)] [string] $Piece)

	$all | Where-Object { $_.piece -eq $Piece } | Select-Object -First 1
}

$index = [ordered]@{}
foreach ($piece in 'launcher', 'bind') {
	if (Select-Newest $piece) {
		$index[$piece] = [ordered]@{ version = (Select-Newest $piece).version; hosts = (Select-Newest $piece).hosts }
	}
}

$versions = [ordered]@{}
foreach ($release in $all | Where-Object { $_.piece -eq 'celvi' }) {
	$entry = [ordered]@{ date = $release.date; reads = $release.reads }
	if ($release['oldestLauncher']) {
		$entry.oldestLauncher = $release.oldestLauncher
	}

	$entry.hosts = $release.hosts
	$entry.llvm = $release.llvm
	$entry.toolchains = $release.toolchains
	$versions[$release.version] = $entry
}

$index.versions = $versions
New-Item -ItemType Directory -Force $Site | Out-Null
$index | ConvertTo-Json -Depth 10 | Set-Content (Join-Path $Site 'index.json')
Write-Host "Wrote index.json with $($versions.Count) Celvi versions"

$launcher = Select-Newest 'launcher'
if (-not $launcher) {
	Write-Host 'No launcher is published, so there are no install scripts yet'
	return
}

foreach ($script in @{ 'install.ps1' = 'win-x64'; 'install.sh' = 'linux-x64' }.GetEnumerator()) {
	$file = $launcher.hosts[$script.Value]
	$text = (Get-Content -Raw (Join-Path $PSScriptRoot "install/$($script.Key)")).
		Replace('{{url}}', $file.url).Replace('{{sha256}}', $file.sha256)
	Set-Content -Path (Join-Path $Site $script.Key) -Value $text -NoNewline
}

Write-Host "Wrote the install scripts for launcher $($launcher.version)"
