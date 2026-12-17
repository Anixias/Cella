#Requires -Version 7
param(
	[Parameter(Mandatory, Position = 0)] [ValidateSet('plan', 'assemble')] [string] $Command,
	[string] $Site,
	[string] $Built,
	[ValidateSet('', 'main', 'release')] [string] $Newest = '',
	[long] $Limit = 800MB
)

. "$PSScriptRoot/Release.Common.ps1"

function Get-Lines {
	$releases = @(gh release list --limit 1000 --json tagName,isDraft --jq '.[] | select(.isDraft | not) | .tagName' |
		Where-Object { $_ -match '^v' } | ForEach-Object { ConvertTo-PlainVersion $_.Substring(1) } | Where-Object { $_ })
	$branches = @(& git -C $Repository ls-remote --heads origin 'release/*' |
		ForEach-Object { ($_ -split 'refs/heads/release/')[1] })
	$releases | Group-Object { "$($_.Major).$($_.Minor)" } |
		ForEach-Object {
			$newest = $_.Group | Sort-Object { [version]$_.Text } | Select-Object -Last 1
			[pscustomobject]@{ Name = $_.Name; Release = $newest.Text; Supported = $branches -contains $_.Name }
		} |
		Sort-Object { [version]"$($_.Name).0" } -Descending
}

function Resolve-Newest {
	param([Parameter(Mandatory)] $Line)

	if ($Newest) {
		return $Newest
	}

	try {
		$live = @(Invoke-RestMethod "$SiteUrl/docs/versions.json") | Select-Object -First 1
	}
	catch {
		return 'release'
	}

	$fromMain = $live -and $live.PSObject.Properties['source'] -and $live.source -eq 'main' -and
		$live.name -eq $Line.Name -and $live.release -eq $Line.Release
	$fromMain ? 'main' : 'release'
}

function Invoke-Plan {
	$lines = @(Get-Lines)
	$newest = if ($lines.Count -gt 0) { Resolve-Newest $lines[0] } else { 'main' }
	$builds = @(if ($lines.Count -eq 0) {
		[ordered]@{ ref = 'main'; name = 'main' }
	}
	else {
		if ($newest -eq 'main') {
			[ordered]@{ ref = 'main'; name = $lines[0].Name }
		}

		foreach ($line in $lines | Where-Object { $_.Supported -and -not ($newest -eq 'main' -and $_ -eq $lines[0]) }) {
			& git -C $Repository fetch --quiet origin "refs/heads/release/$($line.Name)"
			& git -C $Repository diff --quiet "v$($line.Release)" FETCH_HEAD -- site/docs
			if ($LASTEXITCODE -ne 0) {
				[ordered]@{ ref = "release/$($line.Name)"; name = $line.Name }
			}
		}
	})

	$json = ConvertTo-Json -InputObject $builds -Compress
	Write-Host "builds=$json"
	Write-Host "newest=$newest"
	if ($env:GITHUB_OUTPUT) {
		"builds=$json" >> $env:GITHUB_OUTPUT
		"newest=$newest" >> $env:GITHUB_OUTPUT
	}
}

function Copy-Documentation {
	param([Parameter(Mandatory)] [string] $Name, [string] $Release, [Parameter(Mandatory)] [string] $Destination)

	$fresh = Join-Path $Built $Name
	if ($Built -and (Test-Path $fresh)) {
		Write-Host "Using the documentation just built for $Name"
		Copy-Item -Recurse "$fresh/*" $Destination
		return $true
	}

	if (-not $Release) {
		return $false
	}

	$downloads = Join-Path ([IO.Path]::GetTempPath()) "celvi-docs-$Release"
	gh release download "v$Release" --pattern "celvi-docs-$Release.zip" --dir $downloads --clobber
	if ($LASTEXITCODE -ne 0) {
		Write-Host "::warning::v$Release has no documentation"
		return $false
	}

	Expand-Archive -Path (Join-Path $downloads "celvi-docs-$Release.zip") -DestinationPath $Destination -Force
	$true
}

function Invoke-Assemble {
	New-Item -ItemType Directory -Force "$Site/docs" | Out-Null
	foreach ($name in 'index.html', '404.html', 'css', 'fonts', 'img') {
		Copy-Item -Recurse -Force (Join-Path $Repository "site/$name") $Site
	}
	Copy-Item -Force (Join-Path $Repository 'site/docs/docs.css') (Join-Path $Site 'css/docs.css')

	$lines = @(Get-Lines)
	if ($lines.Count -eq 0) {
		Copy-Documentation -Name 'main' -Destination "$Site/docs" | Out-Null
		return
	}

	$published = @(foreach ($line in $lines) {
		$folder = Join-Path $Site "docs/$($line.Name)"
		New-Item -ItemType Directory -Force $folder | Out-Null
		if (Copy-Documentation -Name $line.Name -Release $line.Release -Destination $folder) {
			$line
		}
		else {
			Remove-Item -Recurse -Force $folder
		}
	})

	if ($published.Count -eq 0) {
		return
	}

	Copy-Item -Recurse "$Site/docs/$($published[0].Name)/*" "$Site/docs"
	$size = { (Get-ChildItem $Site -Recurse -File | Measure-Object -Property Length -Sum).Sum }
	foreach ($line in $published | Select-Object -Skip 1 | Where-Object { -not $_.Supported } |
		Sort-Object { [version]"$($_.Name).0" }) {
		if ((& $size) -le $Limit) {
			break
		}

		Write-Host "::warning::Removing the documentation of $($line.Name) from the website to stay under its size limit"
		Remove-Item -Recurse -Force (Join-Path $Site "docs/$($line.Name)")
		$published = @($published | Where-Object Name -ne $line.Name)
	}

	$versions = @($published | ForEach-Object { [ordered]@{ name = $_.Name; supported = $_.Supported } })
	$versions[0].release = $published[0].Release
	$versions[0].source = $Newest ? $Newest : 'release'
	ConvertTo-Json -InputObject $versions -Compress | Set-Content (Join-Path $Site 'docs/versions.json')
	Write-Host "The website has documentation for $(($published.Name) -join ', ')"
}

switch ($Command) {
	'plan' { Invoke-Plan }
	'assemble' { Invoke-Assemble }
}
