# Builds nexus-query.dex from the .java files beside it into -Output. Run by the engine build (native\NexusAndroid.csproj),
# which embeds the result: the repository holds the source only. Needs a JDK 17+ (winget install
# Microsoft.OpenJDK.21); d8 comes from Google's Maven repository, pinned and checked, cached under
# ~\.nexus\nexus-android\tools\build.
param([Parameter(Mandatory)][string]$Output)
$ErrorActionPreference = 'Stop'
$r8Version = '9.6.3'
$r8Sha = '1B6A1AE2E088C7821256C71E1E5DF7B0D0B1E4ED397BEDE779BFE116754895AC'
$tools = Join-Path $HOME '.nexus\nexus-android\tools\build'
$r8 = Join-Path $tools "r8-$r8Version.jar"
if (-not (Test-Path $r8) -or (Get-FileHash $r8 -Algorithm SHA256).Hash -ne $r8Sha) {
    New-Item -ItemType Directory -Force $tools | Out-Null
    Invoke-WebRequest "https://dl.google.com/dl/android/maven2/com/android/tools/r8/$r8Version/r8-$r8Version.jar" -OutFile "$r8.download" -UseBasicParsing
    if ((Get-FileHash "$r8.download" -Algorithm SHA256).Hash -ne $r8Sha) { Remove-Item "$r8.download"; throw 'r8: unexpected SHA-256.' }
    Move-Item "$r8.download" $r8 -Force
}
# JAVA_HOME only when it still holds a JDK: a JDK update (winget) moves it, and running apps keep the old value.
$jdk = if ($env:JAVA_HOME -and (Test-Path -LiteralPath (Join-Path $env:JAVA_HOME 'bin\javac.exe'))) { $env:JAVA_HOME } else {
    (Get-ChildItem 'C:\Program Files\Microsoft', 'C:\Program Files\Eclipse Adoptium', 'C:\Program Files\Java' -Directory -Filter 'jdk-*' -ErrorAction SilentlyContinue |
        Sort-Object Name -Descending | Select-Object -First 1).FullName
}
if (-not $jdk) { throw 'No JDK found: winget install Microsoft.OpenJDK.21' }
$work = Join-Path $tools ("work-" + [guid]::NewGuid().ToString('N').Substring(0, 8))
try {
    New-Item -ItemType Directory -Force "$work\stubs", "$work\classes", "$work\dex" | Out-Null
    $stubs = Get-ChildItem "$PSScriptRoot\stubs" -Recurse -Filter *.java | ForEach-Object FullName
    & "$jdk\bin\javac.exe" --release 11 -nowarn -d "$work\stubs" @stubs
    if ($LASTEXITCODE) { throw 'javac (stubs) failed.' }
    $sources = Get-ChildItem $PSScriptRoot -Filter *.java | ForEach-Object FullName
    & "$jdk\bin\javac.exe" --release 11 -encoding UTF-8 -cp "$work\stubs" -d "$work\classes" @sources
    if ($LASTEXITCODE) { throw 'javac failed.' }
    $classes = @(Get-ChildItem "$work\classes" -Recurse -Filter *.class | ForEach-Object FullName)  # tableau même pour une seule classe
    & "$jdk\bin\java.exe" -cp $r8 com.android.tools.r8.D8 --release --min-api 24 --lib $jdk --output "$work\dex" @classes
    if ($LASTEXITCODE) { throw 'd8 failed.' }
    New-Item -ItemType Directory -Force (Split-Path -Parent ([IO.Path]::GetFullPath($Output))) | Out-Null
    Copy-Item "$work\dex\classes.dex" $Output -Force
    Write-Host "nexus-query.dex built: $Output"
} finally {
    $workAbsolute = [IO.Path]::GetFullPath($work)
    $toolsAbsolute = [IO.Path]::GetFullPath($tools).TrimEnd('\')
    if (-not $workAbsolute.StartsWith($toolsAbsolute + '\', [StringComparison]::OrdinalIgnoreCase) -or $workAbsolute -eq $toolsAbsolute) { throw 'Build cleanup target outside its workspace refused.' }
    if (Test-Path -LiteralPath $workAbsolute) { Remove-Item -LiteralPath $workAbsolute -Recurse -Force -ErrorAction SilentlyContinue }
}
