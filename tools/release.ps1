#Requires -Version 7
param(
	[Parameter(Mandatory, Position = 0)] [ValidateSet('plan', 'notes', 'check')] [string] $Command,
	[string] $Piece,
	[string] $Output,
	[string] $Range
)

. "$PSScriptRoot/Release.Common.ps1"

function Invoke-Git {
	$result = & git -C $Repository @args 2>&1
	if ($LASTEXITCODE -ne 0) {
		throw "git $($args -join ' ') failed: $result"
	}

	$result
}

function Get-ChangelogSection {
	param([Parameter(Mandatory)] [string] $Piece, [Parameter(Mandatory)] [string] $Version)

	$path = Join-Path $Repository (Get-Track $Piece).changelog
	if (-not (Test-Path $path)) {
		return $null
	}

	$lines = @(Get-Content $path)
	$heading = "^## $([regex]::Escape($Version))(\s|$)"
	$start = 0
	while ($start -lt $lines.Count -and $lines[$start] -notmatch $heading) {
		$start++
	}

	if ($start -ge $lines.Count) {
		return $null
	}

	$end = $start + 1
	while ($end -lt $lines.Count -and $lines[$end] -notmatch '^## ') {
		$end++
	}

	if ($end -eq $start + 1) {
		return ''
	}

	($lines[($start + 1)..($end - 1)] -join "`n").Trim()
}

function Set-StepOutput {
	param([Parameter(Mandatory)] [string] $Name, [Parameter(Mandatory)] [AllowEmptyString()] [string] $Value)

	Write-Host "$Name=$Value"
	if ($env:GITHUB_OUTPUT) {
		"$Name=$Value" >> $env:GITHUB_OUTPUT
	}
}

function Invoke-Plan {
	$tags = @(Invoke-Git tag --list)
	$planned = @(foreach ($piece in $PieceTracks.Keys) {
		$version = Get-PieceVersion $piece
		$tag = "$(Get-TagPrefix $piece)$version"
		if ($version -eq '0.0.0' -or $tags -contains $tag) {
			continue
		}

		if (-not (ConvertTo-PlainVersion $version)) {
			throw "$piece's version $version isn't a release version"
		}

		if ($null -eq (Get-ChangelogSection $piece $version)) {
			throw "$((Get-Track $piece).changelog) has no section for $version"
		}

		[ordered]@{ piece = $piece; version = $version; tag = $tag }
	})

	$components = @()
	if (@($planned | Where-Object { $_.piece -eq 'celvi' }).Count -gt 0) {
		$index = Read-PublishedIndex
		$components = @(Get-Components | Where-Object { -not (Find-PublishedComponent -Index $index -Component $_) } |
			ForEach-Object { [ordered]@{ kind = $_.Kind; name = $_.Name } })
	}

	Set-StepOutput pieces (ConvertTo-Json -InputObject $planned -Compress -Depth 3)
	Set-StepOutput components (ConvertTo-Json -InputObject $components -Compress -Depth 3)
	foreach ($piece in $PieceTracks.Keys) {
		Set-StepOutput $piece (@($planned | Where-Object { $_.piece -eq $piece } | ForEach-Object { $_.version }) -join '')
	}

	$site = 'false'
	if ($Range) {
		$changed = & git -C $Repository diff --name-only $Range -- site 2>$null
		$site = ($LASTEXITCODE -ne 0 -or $changed) ? 'true' : 'false'
	}

	Set-StepOutput site $site
}

function Invoke-Notes {
	$version = Get-PieceVersion $Piece
	$section = Get-ChangelogSection $Piece $version
	if ($null -eq $section) {
		throw "$((Get-Track $Piece).changelog) has no section for $version"
	}

	Set-Content -Path $Output -Value ($section ? $section : 'Maintenance release.')
}

function Invoke-Check {
	$problems = [Collections.Generic.List[string]]::new()
	$log = (Invoke-Git log '--format=%B%x00' $Range) -join "`n"
	$markers = @([regex]::Matches($log, '\[~([^\]\s]*)\]') | ForEach-Object { $_.Groups[1].Value } |
		Sort-Object -Unique)
	foreach ($marker in $markers | Where-Object { $_ -notin $PieceTracks.Values }) {
		$names = ($PieceTracks.Values | ForEach-Object { "[~$_]" }) -join ', '
		$problems.Add("[~$marker] names no piece; use one of: $names")
	}

	$index = Read-PublishedIndex
	foreach ($component in Get-Components) {
		$published = Find-PublishedComponent -Index $index -Component $component
		if ($published -and $published['recipe'] -and $published.recipe -ne (Get-ComponentFingerprint $component)) {
			$problems.Add("$($component.Kind) $($component.Name) $($component.Version) changed since it was " +
				'published; give it a new version in components.json')
		}
	}

	$launcher = Get-Content -Raw (Join-Path $Repository 'src/csharp/Celvi.Launcher/Celvi.Launcher.csproj')
	$shared = @([regex]::Matches($launcher, 'Compile Include="\.\.\\([^"]+)"') |
		ForEach-Object { "src/csharp/$($_.Groups[1].Value.Replace('\', '/'))" })
	if ($shared.Count -gt 0 -and (Invoke-Git diff --name-only $Range '--' @shared) -and 'launcher' -notin $markers) {
		Write-Host '::warning::Code the launcher shares with the compiler changed without a [~launcher] note'
	}

	foreach ($problem in $problems) {
		Write-Host "::error::$problem"
	}

	if ($problems.Count -gt 0) {
		exit 1
	}

	Write-Host 'No problems found'
}

switch ($Command) {
	'plan' { Invoke-Plan }
	'notes' { Invoke-Notes }
	'check' { Invoke-Check }
}
