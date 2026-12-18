$ErrorActionPreference='Stop'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    foreach ($test in @('check-web','startup','panel','settings','performance','creator')) {
        node "Tests/$test.cjs"
        if ($LASTEXITCODE -ne 0) {throw "Test failed: $test"}
    }
    dotnet restore Beg1nnnerOS.csproj
    if ($LASTEXITCODE -ne 0) {throw 'Restore failed'}
    dotnet build Beg1nnnerOS.csproj -c Release
    if ($LASTEXITCODE -ne 0) {throw 'Build failed'}
    dotnet test Tests/Regression.csproj -c Release --logger 'console;verbosity=normal'
    if ($LASTEXITCODE -ne 0) {throw 'Tests failed'}
    dotnet publish Beg1nnnerOS.csproj -c Release -r win-x64 --self-contained true -o publish
    if ($LASTEXITCODE -ne 0) {throw 'Publish failed'}
} finally { Pop-Location }
