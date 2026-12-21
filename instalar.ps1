# Copia Buds Switch a una carpeta fija y la activa al iniciar Windows.
$ErrorActionPreference = 'Stop'
$dir = Join-Path $env:USERPROFILE 'BudsSwitch'
$exe = Join-Path $dir 'BudsSwitch.exe'
$here = Join-Path $PSScriptRoot 'BudsSwitch.exe'

Get-Process BudsSwitch -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -eq $exe -or $_.Path -eq $here } |
    ForEach-Object { Stop-Process -Id $_.Id; [void]$_.WaitForExit(5000) }

New-Item -ItemType Directory -Force $dir | Out-Null
Copy-Item $here $exe -Force
Set-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' BudsSwitch "`"$exe`" --tray"
Start-Process $exe '--tray'
Start-Sleep 2

"exe: $(Test-Path $exe)"
"inicio: $((Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run').BudsSwitch)"
"abierta: $(@(Get-Process BudsSwitch | Where-Object Path -eq $exe).Count)"
