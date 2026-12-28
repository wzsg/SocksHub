# Use only in a clean, disposable Windows CI runner.
$ErrorActionPreference='Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {throw 'Requires hosted CI'}
if (Get-Service SocksHub -ErrorAction SilentlyContinue) {throw 'Existing service'}
$version=([xml](Get-Content Directory.Build.props -Raw)).Project.PropertyGroup.Version
$exe=Get-Item "artifacts/release/SocksHub-$version-win-x64-Setup.exe"
$folder=Join-Path $env:ProgramFiles SocksHub
if (Test-Path $folder) {throw 'Existing installation'}
try {
    $setup=Start-Process -FilePath $exe.FullName -ArgumentList '/ALLUSERS /VERYSILENT /NOICONS /NORESTART /TASKS=service' -WindowStyle Hidden -Wait -PassThru
    if ($setup.ExitCode) {throw "Setup exit $($setup.ExitCode)"}
    $svc=Get-Service SocksHub
    $svc.WaitForStatus('Running',[TimeSpan]::FromSeconds(20))
    $pipe=[IO.Pipes.NamedPipeClientStream]::new('.', 'SocksHub.Control.v1',[IO.Pipes.PipeDirection]::InOut,[IO.Pipes.PipeOptions]::Asynchronous,[Security.Principal.TokenImpersonationLevel]::Identification)
    try {
        $pipe.Connect(12000)
        $writer=[IO.StreamWriter]::new($pipe)
        $writer.WriteLine('{"Action":"status"}')
        $writer.Flush()
        $reader=[IO.StreamReader]::new($pipe)
        $result=$reader.ReadLineAsync().WaitAsync([TimeSpan]::FromSeconds(10)).GetAwaiter().GetResult() | ConvertFrom-Json
        if (!$result -or $result.Running -or $result.Users.Count -or $result.Config.Host -ne '127.0.0.1') {throw 'Unexpected initial state'}
    } finally { $pipe.Dispose() }
} finally {
    if (Test-Path "$folder\unins000.exe"){
        $uninstall=Start-Process -FilePath "$folder\unins000.exe" -ArgumentList '/VERYSILENT /NORESTART' -WindowStyle Hidden -Wait -PassThru
        if ($uninstall.ExitCode) {throw 'Uninstall failed'}
    }
}
