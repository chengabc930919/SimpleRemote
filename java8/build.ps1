param([switch]$Test, [switch]$Run, [switch]$Package, [string]$Jdk = $env:JDK8_HOME, [switch]$Standalone)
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
# Export the original ICO frames without resizing or losing their alpha channel.
Add-Type -AssemblyName PresentationCore
$iconPath = (Resolve-Path -LiteralPath '../SimoleRemote/Icon/Logo.ico').Path
$icons = [Windows.Media.Imaging.IconBitmapDecoder]::new([Uri]$iconPath,
    [Windows.Media.Imaging.BitmapCreateOptions]::PreservePixelFormat, [Windows.Media.Imaging.BitmapCacheOption]::OnLoad)
foreach ($frame in $icons.Frames) {
    $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add($frame)
    $out = [IO.File]::Open((Join-Path $PSScriptRoot "$classes/logo-$($frame.PixelWidth).png"), 'CreateNew')
    try { $encoder.Save($out) } finally { $out.Dispose() }
}
# The pinned xterm bundle uses arrows only for webpack wrappers, none capture this or arguments.
# Convert exactly these wrappers for the ES5 WebKit in older JavaFX 8 releases.
Add-Type -AssemblyName System.IO.Compression.FileSystem
$xterm = [IO.Compression.ZipFile]::OpenRead((Join-Path $PSScriptRoot 'lib/xterm-4.19.0.jar'))
try {
    $entry = $xterm.GetEntry('META-INF/resources/webjars/xterm/4.19.0/lib/xterm.js')
    $reader = [IO.StreamReader]::new($entry.Open(), $utf8)
    try { $script = $reader.ReadToEnd() } finally { $reader.Dispose() }
} finally { $xterm.Dispose() }
$wrappers = [regex]'\((e,t(?:,r)?)?\)=>\{'
if ($wrappers.Matches($script).Count -ne 49) { throw 'Unexpected xterm wrappers. Review ES5 compatibility.' }
$script = $wrappers.Replace($script, 'function($1){')
if ($script.Contains('=>')) { throw 'Unconverted arrow in xterm bundle' }
# Screen.flush already runs on a fresh JavaFX turn. Start the first parse after
# both queues are populated. Older WebKit can leave microtasks pending forever.
# Keep xterm's yield timer for long writes and its async parser continuations.
$enqueue = 'this._pendingData+=e.length,this._writeBuffer.push(e),this._callbacks.push(t)'
$startWrite = 'this._writeBuffer.length||(this._bufferOffset=0,setTimeout((function(){return r._innerWrite()}))),' + $enqueue
if ($script.IndexOf($startWrite) -lt 0 -or $script.IndexOf($startWrite) -ne $script.LastIndexOf($startWrite)) {
    throw 'Unexpected xterm write scheduler'
}
$script = $script.Replace($startWrite, $enqueue + ',1===this._writeBuffer.length&&(this._bufferOffset=0,r._innerWrite())')
[IO.File]::WriteAllText((Join-Path $PSScriptRoot "$classes/xterm-es5.js"), $script, $utf8)
$sources = (Get-ChildItem -LiteralPath src -Recurse -Filter '*.java').FullName
& $javac '-J-Dfile.encoding=UTF-8' -encoding UTF-8 -source 8 -target 8 -classpath ($deps -join ';') -d $classes $sources
if ($LASTEXITCODE) { throw 'Compilation failed' }
$manifest = @('Manifest-Version: 1.0', 'Main-Class: remote.Main','Class-Path: .')
foreach ($dep in $deps) { $manifest += "  ../$dep" }
[IO.File]::WriteAllLines((Join-Path $PSScriptRoot 'build/manifest.mf'),[string[]]$manifest,$utf8)
$app = 'build/SimpleRemote-JDK8.jar'
& $jar cfm $app build/manifest.mf -C $classes . -C resources .
if ($LASTEXITCODE) { throw 'Packaging failed' }
if ($Standalone) {
    & $javac '-J-Dfile.encoding=UTF-8' -encoding UTF-8 -source 8 -target 8 -d $classes standalone/Launcher.java
    if ($LASTEXITCODE) { throw 'Launcher compilation failed' }
    $standaloneJar = 'build/SimpleRemote-Standalone.jar'
    & $jar cfe $standaloneJar Launcher -C $classes . -C resources . @deps
    if ($LASTEXITCODE) { throw 'Standalone packaging failed' }
    Write-Output (Join-Path $PSScriptRoot $standaloneJar)
}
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
