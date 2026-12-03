<#
.SYNOPSIS
  Prints the folder of a JDK that the Android build can use (Java 17 to 23; Gradle 8.11 cannot run on newer Java),
  or nothing. Looks at JAVA_HOME, Android Studio's own JDK, then the JDKs installed under Program Files. Used by
  build-apk.bat.
#>
$candidates = @($env:JAVA_HOME, (Join-Path $env:ProgramFiles 'Android\Android Studio\jbr'))
foreach ($vendor in 'Java', 'Microsoft', 'Eclipse Adoptium', 'Zulu') {
    $folder = Join-Path $env:ProgramFiles $vendor
    if (Test-Path -LiteralPath $folder) { $candidates += Get-ChildItem -Directory -LiteralPath $folder | ForEach-Object FullName }
}
foreach ($jdk in $candidates) {
    if (-not $jdk) { continue }
    $release = Join-Path $jdk 'release'
    if (-not (Test-Path -LiteralPath (Join-Path $jdk 'bin\java.exe')) -or -not (Test-Path -LiteralPath $release)) { continue }
    $match = Select-String -LiteralPath $release -Pattern 'JAVA_VERSION="(\d+)' | Select-Object -First 1
    if (-not $match) { continue }
    $major = [int]$match.Matches[0].Groups[1].Value
    if ($major -ge 17 -and $major -le 23) { $jdk; return }
}
