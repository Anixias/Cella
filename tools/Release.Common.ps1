Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

New-Variable -Option Constant -Name Repository -Value (Split-Path -Parent $PSScriptRoot)
New-Variable -Option Constant -Name SiteUrl -Value 'https://celvi-lang.org'
New-Variable -Option Constant -Name IndexUrl -Value "$SiteUrl/index.json"
New-Variable -Option Constant -Name ReleaseUrl -Value 'https://github.com/celvi-lang/celvi/releases/download'
New-Variable -Option Constant -Name OldestLauncher -Value ''
New-Variable -Option Constant -Name Hosts -Value ([ordered]@{
	'win-x64' = @{ Archive = '.zip'; Executable = '.exe' }
	'linux-x64' = @{ Archive = '.tar.gz'; Executable = '' }
})

New-Variable -Option Constant -Name PieceTracks -Value ([ordered]@{
	celvi = ''; launcher = 'launcher'; bind = 'bind'; rider = 'rider'; vscode = 'vscode'
})

function Get-Track {
	param([Parameter(Mandatory)] [string] $Piece)

	if (-not $PieceTracks.Contains($Piece)) {
		throw "Unknown piece '$Piece'"
	}

	$track = (Get-Content -Raw (Join-Path $Repository 'bubbleversion.json') | ConvertFrom-Json).tracks |
		Where-Object { $_.name -eq $PieceTracks[$Piece] } | Select-Object -First 1
	if (-not $track) {
		throw "bubbleversion.json has no track for $Piece"
	}

	$track
}

function Get-TagPrefix {
	param([Parameter(Mandatory)] [string] $Piece)

	if ($PieceTracks[$Piece]) { "$($PieceTracks[$Piece])/v" } else { 'v' }
}

function Read-TargetVersion {
	param([Parameter(Mandatory)] $Target)

	$text = Get-Content -Raw (Join-Path $Repository $Target.file)
	if (-not $Target.pattern) {
		return $text.Trim()
	}

	$match = [regex]::Match($text, $Target.pattern, 'Multiline')
	if (-not $match.Success) {
		throw "$($Target.file) holds no version"
	}

	$match.Groups[$match.Groups.Count -gt 1 ? 1 : 0].Value
}

function Get-PieceVersion {
	param([Parameter(Mandatory)] [string] $Piece)

	Read-TargetVersion (Get-Track $Piece).targets[0]
}

function Get-CelviVersion {
	Get-PieceVersion -Piece celvi
}

function Get-CelviHome {
	if ($env:CELVI_HOME) { $env:CELVI_HOME } elseif ($IsWindows) { 'C:\celvi' } else { Join-Path $HOME '.celvi' }
}

function Get-ComponentVersions {
	Get-Content (Join-Path $Repository 'components.json') -Raw | ConvertFrom-Json -AsHashtable
}

function Get-Components {
	$versions = Get-ComponentVersions
	foreach ($kind in 'llvm', 'toolchains') {
		foreach ($entry in $versions[$kind].GetEnumerator()) {
			[pscustomobject]@{ Kind = $kind; Name = $entry.Key; Version = $entry.Value }
		}
	}
}

function Get-Component {
	param([Parameter(Mandatory)] [string] $Kind, [Parameter(Mandatory)] [string] $Name)

	$component = Get-Components | Where-Object { $_.Kind -eq $Kind -and $_.Name -eq $Name }
	if (-not $component) {
		throw "components.json lists no $Kind component named '$Name'"
	}

	$component
}

function Get-HostName {
	$os = if ($IsWindows) { 'win' } elseif ($IsLinux) { 'linux' } else { throw "Celvi doesn't build on this operating system" }
	"$os-$([Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString().ToLowerInvariant())"
}

function Test-NotFound {
	param([Parameter(Mandatory)] [Management.Automation.ErrorRecord] $ErrorRecord)

	$ErrorRecord.Exception -is [Microsoft.PowerShell.Commands.HttpResponseException] -and
		$ErrorRecord.Exception.Response.StatusCode -eq [Net.HttpStatusCode]::NotFound
}

function Get-VersionAsset {
	param([Parameter(Mandatory)] [string] $Version, [Parameter(Mandatory)] [string] $HostName)

	"celvi-$Version-$HostName$($Hosts[$HostName].Archive)"
}

function Get-ComponentRecipe {
	param([Parameter(Mandatory)] $Component)

	if ($Component.Kind -eq 'llvm') {
		"tools/components/llvm-$($Component.Name).ps1"
	}
	else {
		"tools/components/$($Component.Name).ps1"
	}
}

function Get-ComponentAsset {
	param([Parameter(Mandatory)] $Component)

	if ($Component.Kind -eq 'llvm') {
		"llvm-$($Component.Name)-$($Component.Version)$($Hosts[$Component.Name].Archive)"
	}
	else {
		"$($Component.Name)-$($Component.Version).zip"
	}
}

function Get-LauncherAsset {
	param([Parameter(Mandatory)] [string] $HostName)

	"celvi-launcher-$HostName$($Hosts[$HostName].Executable)"
}

function Get-BindAsset {
	param([Parameter(Mandatory)] [string] $Version, [Parameter(Mandatory)] [string] $HostName)

	"celvi-bind-$Version-$HostName$($Hosts[$HostName].Archive)"
}

function Get-Tar {
	if ($IsWindows) { Join-Path $env:SystemRoot 'System32/tar.exe' } else { 'tar' }
}

function New-Archive {
	param([Parameter(Mandatory)] [string] $Directory, [Parameter(Mandatory)] [string] $Path)

	if (Test-Path $Path) {
		Remove-Item -Force $Path
	}

	New-Item -ItemType Directory -Force (Split-Path -Parent $Path) | Out-Null
	if ($Path.EndsWith('.zip')) {
		Add-Type -AssemblyName System.IO.Compression.FileSystem
		[IO.Compression.ZipFile]::CreateFromDirectory($Directory, $Path, [IO.Compression.CompressionLevel]::Optimal,
			$false)
		return
	}

	& (Get-Tar) -czf $Path -C $Directory .
	if ($LASTEXITCODE -ne 0) {
		throw "Couldn't create $Path"
	}
}

function Expand-Asset {
	param([Parameter(Mandatory)] [string] $Path, [Parameter(Mandatory)] [string] $Destination)

	if (Test-Path $Destination) {
		Remove-Item -Recurse -Force $Destination
	}

	New-Item -ItemType Directory -Force $Destination | Out-Null
	if ($Path.EndsWith('.zip')) {
		Add-Type -AssemblyName System.IO.Compression.FileSystem
		[IO.Compression.ZipFile]::ExtractToDirectory($Path, $Destination)
		return
	}

	& (Get-Tar) -xzf $Path -C $Destination
	if ($LASTEXITCODE -ne 0) {
		throw "Couldn't extract $Path"
	}
}

function Get-FileEntry {
	param([Parameter(Mandatory)] [string] $Path, [Parameter(Mandatory)] [string] $Url)

	[ordered]@{
		url = $Url
		sha256 = (Get-FileHash -Algorithm SHA256 $Path).Hash.ToLowerInvariant()
		size = (Get-Item $Path).Length
	}
}

function Get-ComponentFingerprint {
	param([Parameter(Mandatory)] $Component)

	. (Join-Path $PSScriptRoot 'components/Upstream.ps1')
	$pending = [Collections.Generic.Queue[string]]::new([string[]]@(Get-ComponentRecipe $Component))
	$recipes = [Collections.Generic.List[string]]::new()
	while ($pending.Count -gt 0) {
		$path = $pending.Dequeue()
		if ($recipes.Contains($path)) {
			continue
		}

		$recipes.Add($path)
		$text = Get-Content -Raw (Join-Path $Repository $path)
		foreach ($called in [regex]::Matches($text, '\$PSScriptRoot/([\w-]+)\.ps1')) {
			if ($called.Groups[1].Value -notin 'Common', 'Upstream') {
				$pending.Enqueue("tools/components/$($called.Groups[1].Value).ps1")
			}
		}
	}

	$texts = $recipes | ForEach-Object { (Get-Content -Raw (Join-Path $Repository $_)).ReplaceLineEndings("`n") }
	$pins = [regex]::Matches(($texts -join "`n"), 'Get-Extracted -Name (\w+)') | ForEach-Object { $_.Groups[1].Value } |
		Sort-Object -Unique | ForEach-Object { "$_ $($Upstream[$_].Sha256)" }
	$bytes = [Text.Encoding]::UTF8.GetBytes((@($texts) + @($pins)) -join "`n")
	[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($bytes))
}

function Read-PublishedIndex {
	try {
		(Invoke-WebRequest -Uri $IndexUrl -UseBasicParsing).Content | ConvertFrom-Json -AsHashtable
	}
	catch {
		Write-Host "Can't read ${IndexUrl}: $($_.Exception.Message)"
		$null
	}
}

function Find-PublishedComponent {
	param($Index, [Parameter(Mandatory)] $Component)

	if (-not $Index -or -not $Index.ContainsKey('versions')) {
		return $null
	}

	foreach ($release in $Index.versions.Values) {
		$kind = $release[$Component.Kind]
		$entry = if ($kind) { $kind[$Component.Name] } else { $null }
		if ($entry -and $entry.version -eq $Component.Version) {
			return $entry
		}
	}

	$null
}

function ConvertTo-PlainVersion {
	param([Parameter(Mandatory)] [AllowEmptyString()] [string] $Text)

	if ($Text -notmatch '^(0|[1-9]\d{0,8})\.(0|[1-9]\d{0,8})\.(0|[1-9]\d{0,8})$') {
		return $null
	}

	[pscustomobject]@{ Major = [int]$Matches[1]; Minor = [int]$Matches[2]; Patch = [int]$Matches[3]; Text = $Text }
}
