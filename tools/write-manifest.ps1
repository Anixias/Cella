#Requires -Version 7
param(
	[Parameter(Mandatory)] [ValidateSet('celvi', 'launcher', 'bind')] [string] $Piece,
	[Parameter(Mandatory)] [string] $Assets,
	[string] $Reads = ''
)

. "$PSScriptRoot/Release.Common.ps1"

$version = Get-PieceVersion $Piece
$baseUrl = "$ReleaseUrl/$([Uri]::EscapeDataString("$(Get-TagPrefix $Piece)$version"))"

function Get-AssetEntry {
	param([Parameter(Mandatory)] [string] $Name)

	$path = Join-Path $Assets $Name
	if (-not (Test-Path $path)) {
		throw "Missing $Name"
	}

	Get-FileEntry -Path $path -Url "$baseUrl/$Name"
}

$manifest = [ordered]@{ piece = $Piece; version = $version; date = (Get-Date -AsUTC).ToString('yyyy-MM-dd') }
$hostFiles = [ordered]@{}
foreach ($hostName in $Hosts.Keys) {
	$hostFiles[$hostName] = Get-AssetEntry $(switch ($Piece) {
		'celvi' { Get-VersionAsset -Version $version -HostName $hostName }
		'launcher' { Get-LauncherAsset -HostName $hostName }
		'bind' { Get-BindAsset -Version $version -HostName $hostName }
	})
}

$manifest.hosts = $hostFiles
if ($Piece -eq 'celvi') {
	$plain = ConvertTo-PlainVersion $version
	$manifest.reads = if ($Reads) { $Reads } else { "$($plain.Major).$($plain.Minor).0" }
	if ($OldestLauncher) {
		$manifest.oldestLauncher = $OldestLauncher
	}

	$index = Read-PublishedIndex
	$parts = [ordered]@{ llvm = [ordered]@{}; toolchains = [ordered]@{} }
	foreach ($component in Get-Components | Sort-Object Kind, Name) {
		$recipe = Get-ComponentFingerprint $component
		$asset = Get-ComponentAsset $component
		$entry = if (Test-Path (Join-Path $Assets $asset)) {
			Get-AssetEntry $asset
		}
		else {
			Find-PublishedComponent -Index $index -Component $component
		}

		if (-not $entry) {
			throw "$($component.Kind) $($component.Name) $($component.Version) isn't built by this release or published by an earlier one"
		}

		if ($entry['recipe'] -and $entry.recipe -ne $recipe) {
			throw "$($component.Kind) $($component.Name) $($component.Version) changed since it was published"
		}

		$parts[$component.Kind][$component.Name] = [ordered]@{
			version = $component.Version
			recipe = $recipe
			url = $entry.url
			sha256 = $entry.sha256
			size = $entry.size
		}
	}

	$manifest.llvm = $parts.llvm
	$manifest.toolchains = $parts.toolchains
}

$manifest | ConvertTo-Json -Depth 8 | Set-Content (Join-Path $Assets 'manifest.json')
Write-Host "Wrote the manifest of $Piece $version"
