#Requires -Version 7
param(
	[Parameter(Mandatory)] [string] $Version,
	[switch] $Report,
	[string] $Work = (Join-Path ([IO.Path]::GetTempPath()) 'celvi-reads')
)

. "$PSScriptRoot/Release.Common.ps1"

$current = ConvertTo-PlainVersion $Version
if (-not $current) {
	throw "'$Version' is not a version such as 1.2.3"
}

$older = @(& git -C $Repository tag --list 'v*' | ForEach-Object { ConvertTo-PlainVersion $_.Substring(1) } |
	Where-Object { $_ -and [version]$_.Text -lt [version]$current.Text } |
	Sort-Object { [version]$_.Text } -Descending)

function Test-OlderRelease {
	param([Parameter(Mandatory)] $Release)

	$folder = Join-Path $Work $Release.Text
	if (Test-Path $folder) {
		Remove-Item -Recurse -Force $folder
	}

	New-Item -ItemType Directory -Force $folder | Out-Null
	$archive = "$folder.tar"
	& git -C $Repository archive -o $archive "v$($Release.Text)" src/csharp/Celvi.Tests/Cases/run src/std
	& (Get-Tar) -xf $archive -C $folder
	Remove-Item $archive

	Write-Host "Running the programs of $($Release.Text) on this compiler"
	$env:CELVI_OLDER_RELEASE = $folder
	try {
		dotnet test --project (Join-Path $Repository 'src/csharp/Celvi.Tests') -c Release --no-build `
			--filter-query '/*/*/GoldenTests/Case' > (Join-Path $Work "$($Release.Text)-programs.txt") 2>&1
		$programs = $LASTEXITCODE -eq 0
	}
	finally {
		Remove-Item Env:CELVI_OLDER_RELEASE
	}

	Write-Host "Building the standard library of $($Release.Text) with this compiler"
	dotnet run --project (Join-Path $Repository 'src/csharp/Celvi.Compiler') -c Release --no-build -- `
		build (Join-Path $folder 'src/std/os/os.celp') > (Join-Path $Work "$($Release.Text)-std.txt") 2>&1
	$library = $LASTEXITCODE -eq 0

	Write-Host "$($Release.Text): programs $(if ($programs) { 'work' } else { 'fail' }), library $(if ($library) { 'builds' } else { 'fails' })"
	$programs -and $library
}

New-Item -ItemType Directory -Force $Work | Out-Null
$previousPatch = $older | Where-Object { $_.Major -eq $current.Major -and $_.Minor -eq $current.Minor } |
	Select-Object -First 1
if ($previousPatch -and -not (Test-OlderRelease $previousPatch)) {
	$message = "Programs or the standard library of $($previousPatch.Text) no longer work, so this can't be a patch"
	if (-not $Report) {
		throw $message
	}

	Write-Host "::warning::$message"
}

$reads = "$($current.Major).$($current.Minor).0"
$minors = $older | Where-Object { $_.Major -ne $current.Major -or $_.Minor -ne $current.Minor } |
	Group-Object { "$($_.Major).$($_.Minor)" } | ForEach-Object { $_.Group[0] }
foreach ($release in $minors) {
	if (-not (Test-OlderRelease $release)) {
		break
	}

	$reads = "$($release.Major).$($release.Minor).0"
}

Write-Host "This compiler reads projects from $reads on"
if ($env:GITHUB_OUTPUT) {
	"reads=$reads" >> $env:GITHUB_OUTPUT
}

if ($Report -and $env:GITHUB_STEP_SUMMARY) {
	"This compiler builds projects pinned to Celvi $reads or newer." >> $env:GITHUB_STEP_SUMMARY
}
