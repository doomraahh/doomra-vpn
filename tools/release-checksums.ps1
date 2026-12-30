$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$manifest=[xml](Get-Content -LiteralPath (Join-Path $root 'src/app.manifest') -Raw -Encoding UTF8)
$version=$manifest.assembly.assemblyIdentity.version -replace '\.0\.0$',''
$release=Join-Path $root 'releases'
$name="doomraVPN-$version"
$artifacts=@("$name-windows-x64.zip","$name-setup-windows-x64.exe")
$lines=foreach($file in $artifacts) {
    $item=Get-Item -LiteralPath (Join-Path $release $file)
    # Inno Setup pads the string resource with spaces.
    if ($item.Extension -eq '.exe' -and [version]$item.VersionInfo.FileVersion.TrimEnd() -ne [version]"$version.0.0") {
        throw "Unexpected setup version in $file"
    }
    (Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash.ToLowerInvariant()+'  '+$file
}
$lines | Set-Content -LiteralPath (Join-Path $release "$name-SHA256SUMS.txt") -Encoding ASCII
$lines
