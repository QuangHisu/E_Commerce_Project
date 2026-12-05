$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '../E_Commerce_Project/E_Commerce_Project.csproj'
$previousPassword = $env:Seed__Password
try {
    if ([string]::IsNullOrWhiteSpace($env:Seed__Password)) {
        $secure = Read-Host 'Password for the 10 new sample users (12-128 characters)' -AsSecureString
        $env:Seed__Password = [System.Net.NetworkCredential]::new('', $secure).Password
    }
    if ($env:Seed__Password.Length -lt 12 -or $env:Seed__Password.Length -gt 128) {
        throw 'Use a password between 12 and 128 characters.'
    }
    & dotnet run --project $project --launch-profile http -- --seed
    if ($LASTEXITCODE -ne 0) { throw 'Seeding failed. Check MongoDB configuration and the error above.' }
}
finally {
    $env:Seed__Password = $previousPassword
}
