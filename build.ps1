$ErrorActionPreference="Stop"
Push-Location $PSScriptRoot
try {
    dotnet build -c Debug -p:Fixtures=true
    if($LASTEXITCODE){throw "Fixture build failed"}
    & .\bin\Debug\net10.0-windows\win-x64\MiniCleaner.exe
    if($LASTEXITCODE){throw "Tests failed"}
    dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o dist
    if($LASTEXITCODE){throw "Portable build failed"}
    dotnet publish -c Release -r win-x64 --self-contained true -p:DebugType=None -o bin\setup-files
    if($LASTEXITCODE){throw "Publish failed"}
    $iscc=Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'
    if(!(Test-Path $iscc)){$iscc=(Get-Command ISCC.exe).Source}
    & $iscc /Qp Installer.iss
    if($LASTEXITCODE){throw "Installer build failed"}
    Get-ChildItem .\dist\*.exe | Get-FileHash
} finally { Pop-Location }
