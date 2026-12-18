param([switch]$Test, [switch]$Run, [switch]$Package, [string]$Jdk = $env:JDK8_HOME)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
if (!$Jdk) { $Jdk = Split-Path (Split-Path (Get-Command javac.exe).Source) }
if (!(Test-Path -LiteralPath "$Jdk\jre\lib\ext\jfxrt.jar")) {
    throw 'Set JDK8_HOME to a JDK 8 with JavaFX and WebKit.'
}
$java = "$Jdk\bin\java.exe"
$javac = "$Jdk\bin\javac.exe"
$jar = "$Jdk\bin\jar.exe"
$utf8 = [Text.UTF8Encoding]::new($false)
[Console]::OutputEncoding = $utf8
foreach ($dir in 'build', 'lib') {
    if (!(Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir | Out-Null }
}
$deps = foreach ($line in ((Get-Content -Raw -Encoding utf8 -LiteralPath 'dependencies.txt') -split '\r?\n')) {
    if (!$line) { continue }
    $sha, $path = $line -split ' '
    $file = 'lib/' + (Split-Path -Leaf $path)
    if (!(Test-Path -LiteralPath $file)) {
        & curl.exe -fsSL --retry 2 --max-time 120 --output "$file.part" "https://repo.maven.apache.org/maven2/$path"
        if ($LASTEXITCODE -or (Get-FileHash -LiteralPath "$file.part" -Algorithm SHA256).Hash -ne $sha) {
            throw "Download or checksum failed: $path"
        }
        Move-Item -LiteralPath "$file.part" -Destination $file
    }
    if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $sha) { throw "Checksum mismatch: $file" }
    $file
}
$classes = 'build/classes-' + [Guid]::NewGuid().ToString('N')
New-Item -ItemType Directory -Path $classes | Out-Null
$sources = (Get-ChildItem -LiteralPath src -Recurse -Filter '*.java').FullName
& $javac '-J-Dfile.encoding=UTF-8' -encoding UTF-8 -source 8 -target 8 -classpath ($deps -join ';') -d $classes $sources
if ($LASTEXITCODE) { throw 'Compilation failed' }
$manifest = @('Manifest-Version: 1.0', 'Main-Class: remote.Main','Class-Path: .')
foreach ($dep in $deps) { $manifest += "  ../$dep" }
[IO.File]::WriteAllLines((Join-Path $PSScriptRoot 'build/manifest.mf'),[string[]]$manifest,$utf8)
$app = 'build/SimpleRemote-JDK8.jar'
& $jar cfm $app build/manifest.mf -C $classes . -C resources .
if ($LASTEXITCODE) { throw 'Packaging failed' }
if ($Test) {
    $tests = (Get-ChildItem -LiteralPath test -Filter '*.java').FullName
    & $javac '-J-Dfile.encoding=UTF-8' -encoding UTF-8 -source 8 -target 8 -classpath "$app;$($deps -join ';')" -d $classes $tests
    if ($LASTEXITCODE) { throw 'Test compilation failed' }
    & $java '-Dfile.encoding=UTF-8' -ea -cp "$app;$classes" remote.Checks
    if ($LASTEXITCODE) { throw 'Tests failed' }
}
if ($Package) {
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $target = Join-Path $PSScriptRoot 'build/SimpleRemote-JDK8.zip'
    $stream = [IO.File]::Open($target, [IO.FileMode]::Create, [IO.FileAccess]::Write)
    try {
        $zip = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($path in (@($app,'run.cmd','README.md','PORTING.md','dependencies.txt') + $deps)) {
                [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, (Join-Path $PSScriptRoot $path), $path) | Out-Null
            }
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, (Join-Path $PSScriptRoot '../LICENSE'), 'LICENSE') | Out-Null
        } finally { $zip.Dispose() }
    } finally { $stream.Dispose() }
    Write-Output $target
}
if ($Run) { & $java -jar $app }
