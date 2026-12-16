#Requires -Version 7
param(
	[Parameter(Mandatory)] [string] $Piece,
	[Parameter(Mandatory)] [string] $Artifacts,
	[Parameter(Mandatory)] [string] $Output,
	[string] $Reads = ''
)

. "$PSScriptRoot/Release.Common.ps1"

$version = Get-PieceVersion $Piece
$patterns = switch ($Piece) {
	'celvi' { "celvi-$version-*" }
	'launcher' { 'celvi-launcher-*' }
	'bind' { "celvi-bind-$version-*" }
	'rider' { "celvi-rider-$version.zip" }
	'vscode' { "celvi-$version.vsix" }
}

New-Item -ItemType Directory -Force $Output | Out-Null
$files = @(Get-ChildItem $Artifacts -Recurse -File -Filter $patterns)
if ($Piece -eq 'celvi') {
	$files += @(Get-ChildItem $Artifacts -Recurse -File -Filter "celvi-docs-$version.zip")
	$files += @(Get-ChildItem $Artifacts -Directory -Filter 'component-*' | Get-ChildItem -File)
}

if ($files.Count -eq 0) {
	throw "No files for $Piece $version in $Artifacts"
}

$files | Copy-Item -Destination $Output
if ($Piece -in 'celvi', 'launcher', 'bind') {
	& "$PSScriptRoot/write-manifest.ps1" -Piece $Piece -Assets $Output -Reads $Reads
}

Get-ChildItem $Output -File | Sort-Object Name | ForEach-Object {
	"$((Get-FileHash -Algorithm SHA256 $_.FullName).Hash.ToLowerInvariant())  $($_.Name)"
} | Set-Content (Join-Path $Output 'SHA256SUMS')

Get-ChildItem $Output -File | ForEach-Object { Write-Host "  $($_.Name)" }
