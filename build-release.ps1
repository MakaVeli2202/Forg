$ErrorActionPreference = 'Stop'
$version = ([xml](Get-Content Forge/Forge.csproj -Raw)).Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid version' }
if ($env:GITHUB_REF_TYPE -eq 'tag' -and $env:GITHUB_REF_NAME -cne "v$version") {
    throw 'Release tag must match the project version'
}
& "$env:RUNNER_TEMP/inno/tools/ISCC.exe" /Qp "/DBuildVersion=$version" Forge.iss
if ($LASTEXITCODE) { throw 'Installer compilation failed' }
Compress-Archive -Path publish/Forge.exe,publish/Config -DestinationPath dist/Forge-Windows.zip
git archive --format=zip --prefix=Forg/ -o dist/Forge-Source.zip HEAD -- . ':(exclude)Forge/Resources/Installers' ':(exclude).vscode'
if ($LASTEXITCODE) { throw 'Source export failed' }
Expand-Archive dist/Forge-Windows.zip "$env:RUNNER_TEMP/check"
foreach ($item in 'Forge.exe','Config/apps.json','Config/dns.json','Config/tweaks.json') {
    if ((Get-FileHash "$env:RUNNER_TEMP/check/$item").Hash -ne (Get-FileHash "publish/$item").Hash) {
        throw "Archive mismatch for $item"
    }
}
foreach ($name in 'Forge-Setup.exe','Forge-Windows.zip','Forge-Source.zip') {
    "$((Get-FileHash "dist/$name").Hash)  $name" | Add-Content dist/SHA256SUMS.txt -Encoding ascii
}
Get-Content dist/SHA256SUMS.txt
