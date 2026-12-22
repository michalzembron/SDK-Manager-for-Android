param(
    [ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+$')]
    [string]$Version = '1.0.0',
    [string]$MakeNSIS = "${env:ProgramFiles(x86)}\NSIS\makensis.exe"
)

$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot)
try {
    if (!(Test-Path -LiteralPath $MakeNSIS)) { throw "NSIS compiler not found: $MakeNSIS" }
    $project = 'SdkManagerForAndroid'
    $app = 'SDK Manager for Android'
    $base = "SDK-Manager-for-Android-v$Version"
    New-Item -ItemType Directory -Force artifacts | Out-Null

    dotnet publish "$project/$project.csproj" -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true "-p:Version=$Version" -o publish
    if ($LASTEXITCODE) { throw 'Publish failed' }

    # Use the runtime dependency list so the notices match the packaged versions.
    $deps = Get-Content "$project/bin/Release/net10.0/win-x64/$app.deps.json" -Raw | ConvertFrom-Json
    $assets = Get-Content "$project/obj/project.assets.json" -Raw | ConvertFrom-Json
    $roots = $assets.packageFolders.PSObject.Properties.Name
    $mit = (Get-Content LICENSE -Encoding UTF8 -Raw) -replace '(?s)^.*?Permission is hereby', 'Permission is hereby'
    $notices = foreach ($entry in $deps.libraries.PSObject.Properties) {
        if ($entry.Value.type -eq 'project') { continue }
        $package = $entry.Name -replace '^runtimepack\.', ''
        $dir = $roots | ForEach-Object { Join-Path $_ $package } | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
        if (!$dir) { throw "Package not found: $package" }
        "=== $package ==="
        $files = Get-ChildItem -LiteralPath $dir -File | Where-Object Name -Match '^(license|third[-.]?party[-.]?notices)(\.txt|\.md)?$'
        if ($files) {
            $files | Get-Content -Encoding UTF8 -Raw
        } else {
            [xml]$spec = Get-Content "$dir/*.nuspec" -Encoding UTF8 -Raw
            $metadata = $spec.package.metadata
            if ($metadata.license.InnerText -ne 'MIT' -or !$metadata.copyright) {
                throw "Review license for $package"
            }
            $metadata.copyright
            $mit
        }
    }
    $notices += Get-Content "$PSScriptRoot/Inter-LICENSE.txt" -Encoding UTF8 -Raw
    $noticePath = 'artifacts/THIRD-PARTY-NOTICES.txt'
    $notices -join "`r`n`r`n" | Set-Content $noticePath -Encoding UTF8

    & $MakeNSIS /V2 /INPUTCHARSET UTF8 "/DVERSION=$Version" "$PSScriptRoot/windows.nsi"
    if ($LASTEXITCODE) { throw 'NSIS compilation failed' }
    $setup = "artifacts/$base-Setup.exe"
    $zip = "artifacts/$base-win-x64.zip"
    Compress-Archive -LiteralPath "publish/$app.exe", 'LICENSE', $noticePath -DestinationPath $zip -Force
    Get-FileHash -LiteralPath $setup, $zip -Algorithm SHA256 | ForEach-Object {
        "$($_.Hash.ToLowerInvariant())  $(Split-Path $_.Path -Leaf)"
    } | Set-Content "artifacts/$base-SHA256.txt" -Encoding ASCII
} finally {
    Pop-Location
}
