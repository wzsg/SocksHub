Set-Location "$PSScriptRoot\.."
dotnet build -c Release
exit $LASTEXITCODE
