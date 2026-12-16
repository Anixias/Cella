$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$root = if ($env:CELVI_HOME) { $env:CELVI_HOME } else { 'C:\celvi' }
$url = '{{url}}'
$sha256 = '{{sha256}}'

if (-not [Environment]::Is64BitOperatingSystem) {
	throw 'Celvi needs 64-bit Windows'
}

$temporary = Join-Path ([IO.Path]::GetTempPath()) ([IO.Path]::GetRandomFileName())
New-Item -ItemType Directory -Force $temporary | Out-Null
try {
	Write-Host 'Downloading the Celvi launcher'
	$download = Join-Path $temporary 'celvi.exe'
	Invoke-WebRequest -Uri $url -OutFile $download -UseBasicParsing
	if ((Get-FileHash -Algorithm SHA256 $download).Hash -ne $sha256) {
		throw "The launcher doesn't match its published checksum"
	}

	New-Item -ItemType Directory -Force $root | Out-Null
	$launcher = Join-Path $root 'celvi.exe'
	Copy-Item $download $launcher -Force
}
finally {
	Remove-Item -Recurse -Force $temporary
}

& $launcher self install
if ($LASTEXITCODE -ne 0) {
	exit $LASTEXITCODE
}

& $launcher install
exit $LASTEXITCODE
