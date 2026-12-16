#Requires -Version 7
param(
	[Parameter(Mandatory)] [string] $Piece,
	[Parameter(Mandatory)] [string] $Tag,
	[Parameter(Mandatory)] [string] $Version,
	[Parameter(Mandatory)] [string] $Files,
	[Parameter(Mandatory)] [string] $Commit,
	[Parameter(Mandatory)] [string] $Branch
)

. "$PSScriptRoot/Release.Common.ps1"

$titles = @{
	celvi = 'Celvi'
	launcher = 'Celvi launcher'
	bind = 'celvi bind'
	rider = 'Celvi for Rider'
	vscode = 'Celvi for VS Code'
}

function Invoke-Native {
	& $args[0] @($args | Select-Object -Skip 1)
	if ($LASTEXITCODE -ne 0) {
		throw "$($args -join ' ') failed"
	}
}

$notes = Join-Path ([IO.Path]::GetTempPath()) "notes-$Piece.md"
& "$PSScriptRoot/release.ps1" notes -Piece $Piece -Output $notes

$existing = gh release view $Tag --json isDraft 2>$null | ConvertFrom-Json
if ($existing -and -not $existing.isDraft) {
	throw "$Tag is already published"
}

if ($existing) {
	Write-Host "Removing the unfinished draft of $Tag"
	Invoke-Native gh release delete $Tag --yes
}

$latest = 'false'
if ($Piece -eq 'celvi') {
	$newest = @(& git -C $Repository tag --list 'v*' | ForEach-Object { ConvertTo-PlainVersion $_.Substring(1) } |
		Where-Object { $_ } | ForEach-Object { [version]$_.Text }) + [version]$Version | Sort-Object | Select-Object -Last 1
	$latest = ($newest -eq [version]$Version).ToString().ToLowerInvariant()
}

$assets = @(Get-ChildItem $Files -File | ForEach-Object FullName)
Invoke-Native gh release create $Tag --draft --target $Commit --title "$($titles[$Piece]) $Version" `
	--notes-file $notes "--latest=$latest" @assets
Invoke-Native gh release edit $Tag --draft=false
Write-Host "Published $Tag"

if ($Piece -ne 'celvi') {
	return
}

$plain = ConvertTo-PlainVersion $Version
$line = "release/$($plain.Major).$($plain.Minor)"
if ($Branch -eq $line) {
	return
}

& git -C $Repository fetch origin "refs/heads/${line}:refs/remotes/origin/$line" 2>$null
if ($LASTEXITCODE -ne 0) {
	Invoke-Native git -C $Repository push origin "${Commit}:refs/heads/$line"
	Write-Host "Created $line"
	return
}

& git -C $Repository merge-base --is-ancestor "origin/$line" $Commit
if ($LASTEXITCODE -eq 0) {
	Invoke-Native git -C $Repository push origin "${Commit}:refs/heads/$line"
	Write-Host "Moved $line to this release"
}
else {
	Write-Host "::warning::$line has commits that $Branch doesn't, so it stays where it is"
}
