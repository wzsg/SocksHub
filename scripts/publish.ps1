param([string]$Compiler = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe")
$ErrorActionPreference='Stop'
Set-Location "$PSScriptRoot\.."
$version=([xml](Get-Content Directory.Build.props -Raw)).Project.PropertyGroup.Version
$stem="SocksHub-$version-win-x64"
$dir="$PWD/artifacts/build-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $dir | Out-Null
foreach ($app in 'Desktop','Service'){
    dotnet publish "src/SocksHub.$app" -r win-x64 -c Release --self-contained true -p:DebugType=None -p:DebugSymbols=false -o "$dir/$app"
    if ($LASTEXITCODE) { throw "Cannot publish $app" }
}
$dest=New-Item -Force -ItemType Directory artifacts/release
Copy-Item LICENSE,README.md,README.zh-CN.md "$dir/Desktop/"
Copy-Item "$dir/Desktop" "$dir/Portable" -Recurse
New-Item "$dir/Portable/portable.flag" -ItemType File | Out-Null
$zip="$dest/$stem-Portable.zip"
$setup="$dest/$stem-Setup.exe"
[IO.Compression.ZipFile]::CreateFromDirectory((Resolve-Path "$dir/Portable").Path,"$dir/portable.zip")
Copy-Item "$dir/portable.zip" $zip -Force
$lang="$dir/ChineseSimplified.isl"
Invoke-WebRequest https://raw.githubusercontent.com/jrsoftware/issrc/ca07b477ff65c0688714bd7b8179fbd2630183bf/Files/Languages/ChineseSimplified.isl -OutFile $lang
if((Get-FileHash $lang).Hash -ne 'E0B0B350E2245F3C5E65586DFE43D574F6E7F06F2261149ABA284954B3FC9A8D'){throw 'Translation mismatch'}
if(!(Test-Path $Compiler)){$Compiler="${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"}
& $Compiler /Q "/DStage=$((Resolve-Path $dir).Path)" "/DVersion=$version" installer/SocksHub.iss
if ($LASTEXITCODE) {throw 'Setup failed'}
Get-FileHash $zip,$setup | ForEach-Object { $_.Hash.ToLowerInvariant()+'  '+[IO.Path]::GetFileName($_.Path) } | Set-Content "$dest/SHA256SUMS.txt" -Encoding ascii
