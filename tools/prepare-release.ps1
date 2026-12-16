#Requires -Version 7
param(
	[Parameter(Mandatory)] [string] $Piece,
	[ValidateSet('patch', 'minor', 'major')] [string] $Kind = 'patch',
	[string] $Version = '',
	[string] $Notes = (Join-Path ([IO.Path]::GetTempPath()) 'celvi-release-notes.md')
)

. "$PSScriptRoot/Release.Common.ps1"

function Invoke-Git {
	$output = & git -C $Repository @args 2>&1
	if ($LASTEXITCODE -ne 0) {
		throw "git $($args -join ' ') failed: $output"
	}

	$output
}

function Read-Text {
	param([Parameter(Mandatory)] [string] $Path)

	if (Test-Path $Path) { [IO.File]::ReadAllText($Path) } else { '' }
}

function Write-Text {
	param([Parameter(Mandatory)] [string] $Path, [Parameter(Mandatory)] [string] $Text)

	$bom = (Test-Path $Path) -and ([IO.File]::ReadAllBytes($Path) | Select-Object -First 3 | Join-String) -eq '239187191'
	New-Item -ItemType Directory -Force (Split-Path -Parent $Path) | Out-Null
	[IO.File]::WriteAllText($Path, $Text, [Text.UTF8Encoding]::new($bom))
}

function Get-Notes {
	param([AllowEmptyString()] [string] $Since, [AllowEmptyString()] [string] $Track)

	$range = if ($Since) { "refs/tags/$Since..HEAD" } else { 'HEAD' }
	$log = (Invoke-Git log --reverse '--format=%B%x00' $range) -join "`n"
	foreach ($message in $log -split [char]0) {
		$markers = [regex]::Matches($message, '\[~([^\]\s]*)\]')
		for ($i = 0; $i -lt $markers.Count; $i++) {
			if ($markers[$i].Groups[1].Value -ne $Track) {
				continue
			}

			$start = $markers[$i].Index + $markers[$i].Length
			$end = if ($i + 1 -lt $markers.Count) { $markers[$i + 1].Index } else { $message.Length }
			$block = $message.Substring($start, $end - $start).Trim()
			if ($block) {
				$block
			}
		}
	}
}

$track = Get-Track $Piece
$prefix = Get-TagPrefix $Piece
$released = @(Invoke-Git tag --merged HEAD --list "$prefix*" |
	ForEach-Object { ConvertTo-PlainVersion $_.Substring($prefix.Length) } | Where-Object { $_ })
$last = $released | Sort-Object -Property Major, Minor, Patch | Select-Object -Last 1
$current = Get-PieceVersion $Piece
$expected = if ($last) { $last.Text } else { '0.0.0' }
if ($current -ne $expected) {
	throw "$Piece $current is waiting to be published"
}

$next = if ($Version) {
	ConvertTo-PlainVersion $Version
}
elseif (-not $last) {
	ConvertTo-PlainVersion '0.1.0'
}
else {
	switch ($Kind) {
		'major' { ConvertTo-PlainVersion "$($last.Major + 1).0.0" }
		'minor' { ConvertTo-PlainVersion "$($last.Major).$($last.Minor + 1).0" }
		default { ConvertTo-PlainVersion "$($last.Major).$($last.Minor).$($last.Patch + 1)" }
	}
}

if (-not $next) {
	throw "'$Version' is not a version such as 1.2.3"
}

if ($last -and [version]$next.Text -le [version]$last.Text) {
	throw "$Piece $($next.Text) isn't newer than $($last.Text)"
}

$tag = "$prefix$($next.Text)"
if (Invoke-Git tag --list $tag) {
	throw "$tag already exists"
}

foreach ($target in $track.targets) {
	$path = Join-Path $Repository $target.file
	$text = Read-Text $path
	if (-not $target.pattern) {
		$text = $next.Text + $text.Substring($text.TrimEnd().Length)
		if ($text -eq $next.Text) {
			$text += "`n"
		}
	}
	else {
		$match = [regex]::Match($text, $target.pattern, 'Multiline')
		if (-not $match.Success) {
			throw "$($target.file) holds no version"
		}

		$group = $match.Groups[$match.Groups.Count -gt 1 ? 1 : 0]
		$text = $text.Substring(0, $group.Index) + $next.Text + $text.Substring($group.Index + $group.Length)
	}

	Write-Text $path $text
}

$entries = @(Get-Notes -Since ($last ? "$prefix$($last.Text)" : '') -Track $track.name)
$changelogPath = Join-Path $Repository $track.changelog
$changelog = Read-Text $changelogPath
$newline = $changelog.Contains("`r`n") ? "`r`n" : "`n"
$section = "## $($next.Text) - $((Get-Date).ToString('yyyy-MM-dd'))$newline"
if ($entries.Count -gt 0) {
	$section += $newline + ($entries -join $newline).ReplaceLineEndings($newline) + $newline
}

if (-not $changelog) {
	$changelog = '# Changelog'
}

$title = [regex]::Match($changelog, '\A#[ \t][^\r\n]*')
$changelog = if ($title.Success) {
	$rest = $changelog.Substring($title.Length).TrimStart("`r", "`n")
	$title.Value + $newline + $newline + $section + ($rest ? $newline + $rest : '')
}
else {
	$section + $newline + $changelog
}

Write-Text $changelogPath $changelog
Set-Content -Path $Notes -Value ($entries ? ($entries -join "`n`n") : 'Maintenance release.')

if ($env:GITHUB_OUTPUT) {
	"tag=$tag" >> $env:GITHUB_OUTPUT
	"version=$($next.Text)" >> $env:GITHUB_OUTPUT
}

$count = if ($entries.Count -eq 1) { '1 note' } else { "$($entries.Count) notes" }
Write-Host "Prepared $tag with $count since $(if ($last) { "$prefix$($last.Text)" } else { 'the first commit' })"
