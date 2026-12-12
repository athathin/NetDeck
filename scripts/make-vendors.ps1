# Builds NetDeck's device-maker list (Assets\vendors.txt.gz) from Wireshark's "manuf" file, which is the IEEE MAC prefix
# registry in one file. Run it now and then to pick up new makers; NetDeck itself never goes online.
#   powershell -ExecutionPolicy Bypass -File scripts\make-vendors.ps1 [-Manuf path\to\manuf]
# Output lines: "<hex prefix>\t<maker>", the prefix 6 (/24), 7 (/28) or 9 (/36) hex digits long.
param([string]$Manuf = '', [string]$Out = (Join-Path $PSScriptRoot '..\NetDeck\Assets\vendors.txt.gz'))
$ErrorActionPreference = 'Stop'
if (-not $Manuf) {
  $Manuf = Join-Path $env:TEMP 'netdeck-manuf.txt'
  Invoke-WebRequest -UseBasicParsing -Uri 'https://www.wireshark.org/download/automated/data/manuf' -OutFile $Manuf
}
$lines = [IO.File]::ReadAllLines($Manuf, [Text.Encoding]::UTF8)
$sb = New-Object Text.StringBuilder
$count = 0
foreach ($line in $lines) {
  if ($line.Length -eq 0 -or $line[0] -eq '#') { continue }
  $parts = $line.Split("`t")
  if ($parts.Count -lt 2) { continue }
  $prefix = $parts[0].Trim()
  $name = if ($parts.Count -ge 3 -and $parts[2].Trim()) { $parts[2].Trim() } else { $parts[1].Trim() }
  $bits = 24
  if ($prefix.Contains('/')) { $bits = [int]$prefix.Split('/')[1]; $prefix = $prefix.Split('/')[0] }
  $hex = $prefix.Replace(':', '').Replace('-', '').ToUpperInvariant()
  $digits = [int]($bits / 4)
  if ($hex.Length -lt $digits -or ($digits -ne 6 -and $digits -ne 7 -and $digits -ne 9)) { continue }
  [void]$sb.Append($hex.Substring(0, $digits)).Append("`t").Append($name).Append("`n")
  $count++
}
$bytes = [Text.Encoding]::UTF8.GetBytes($sb.ToString())
$fs = [IO.File]::Create($Out)
$gz = New-Object IO.Compression.GZipStream $fs, ([IO.Compression.CompressionLevel]::Optimal)
$gz.Write($bytes, 0, $bytes.Length)
$gz.Close(); $fs.Close()
"$count makers written to $Out ($([math]::Round((Get-Item $Out).Length / 1KB)) KB)"
