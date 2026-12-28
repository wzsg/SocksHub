Set-Location "$PSScriptRoot\.."
dotnet test -c Release
exit $LASTEXITCODE
