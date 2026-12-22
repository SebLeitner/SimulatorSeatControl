# Build and test using the current .NET 10 SDK. Works from any directory.
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    dotnet build SimulatorSeatControl.slnx -c Release
    if ($LASTEXITCODE) { throw 'Build failed.' }
    dotnet run --project tests -c Release --no-build
    if ($LASTEXITCODE) { throw 'Tests failed.' }

    $output = Join-Path (Get-Location) 'dist/SimulatorSeatControl-win-x64'
    dotnet publish App -c Release -r win-x64 --self-contained true -o $output `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None
    if ($LASTEXITCODE) { throw 'Publish failed.' }

    # Never package user shortcuts, local mappings or other files left in dist.
    $exe = Join-Path $output 'SimulatorSeatControl.exe'
    Compress-Archive -LiteralPath $exe, 'README.md' -DestinationPath "$output.zip" -Force
    Write-Host "Portable ZIP: $output.zip"
} finally {
    Pop-Location
}
