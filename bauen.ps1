<#
Baut das Windows-Setup und die Android-App in den Ordner „ausgabe“.
Voraussetzungen: .NET SDK 10, Inno Setup 6, JDK 17, Android SDK 35 (ANDROID_HOME oder local.properties).

Zum Signieren der App vier Umgebungsvariablen setzen: KEYSTORE_FILE, KEYSTORE_PASSWORD, KEY_ALIAS, KEY_PASSWORD.
Ohne Schlüssel entsteht eine Testfassung (Debug), die sich ebenfalls installieren lässt.
#>
param([switch]$NurWindows, [switch]$NurApp)
$ErrorActionPreference = 'Stop'
$version = '1.0.0'   # auch in Directory.Build.props und app/build.gradle.kts ändern
Set-Location $PSScriptRoot
function Test-Ergebnis($schritt) { if ($LASTEXITCODE -ne 0) { throw "$schritt fehlgeschlagen (Code $LASTEXITCODE)" } }
New-Item -ItemType Directory -Force ausgabe | Out-Null

if (-not $NurApp) {
    $publish = Join-Path $env:LOCALAPPDATA 'Waechterkontrolle-Build\setup'
    if (Test-Path $publish) { Remove-Item -Recurse -Force $publish }
    dotnet test src\Waechterkontrolle.Leitstelle.Tests
    Test-Ergebnis 'Tests'
    dotnet publish src\Waechterkontrolle.Leitstelle.App -c Release -r win-x64 --self-contained -o $publish
    Test-Ergebnis 'Windows-Programm'
    # Startprobe ohne Fenster: fehlen eingebettete Teile, stürzt das Programm hier ab und nicht erst beim Anwender
    $probe = Join-Path $env:TEMP 'Waechterkontrolle-Startprobe'
    $p = Start-Process "$publish\Waechterkontrolle-Leitstelle.exe" -ArgumentList "--auto --datenordner `"$probe`"" -PassThru -Wait
    if ($p.ExitCode -ne 0) { throw "Startprobe fehlgeschlagen (Code $($p.ExitCode))" }
    $iscc = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
    & $iscc /Qp "/DAppVersion=$version" "/DQuelle=$publish" installer\Waechterkontrolle-Leitstelle.iss
    Test-Ergebnis 'Setup'
}
if (-not $NurWindows) {
    $art = if ($env:KEYSTORE_FILE) { 'release' } else { 'debug' }
    .\gradlew.bat "assemble$art"
    Test-Ergebnis 'Android-App'
    Copy-Item "app\build\outputs\apk\$art\app-$art.apk" "ausgabe\Waechterkontrolle-Streife-$version$(if ($art -eq 'debug') { '-debug' }).apk"
}
Get-ChildItem ausgabe | Select-Object Name, Length
