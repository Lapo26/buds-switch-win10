# Compila con el compilador de C# que ya trae Windows; no hace falta instalar nada.
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /codepage:65001 /target:winexe /platform:x64 "/win32icon:$PSScriptRoot\buds.ico" "/out:$PSScriptRoot\BudsSwitch.exe" "$PSScriptRoot\BudsSwitch.cs"
exit $LASTEXITCODE
