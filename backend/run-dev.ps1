
$ErrorActionPreference = "Stop"

Set-Location $PSScriptRoot

# Load environment variables from backend/.env
$envFile = Join-Path $PSScriptRoot ".env"

if (!(Test-Path $envFile)) {
    throw "backend/.env not found."
}

Get-Content $envFile | ForEach-Object {
    $line = $_.Trim()

    if (!$line -or $line.StartsWith("#") -or !$line.Contains("=")) {
        return
    }

    $parts = $line -split "=", 2
    $name = $parts[0].Trim()
    $value = $parts[1].Trim()

    if ($value.Length -ge 2) {
        if (($value.StartsWith('"') -and $value.EndsWith('"')) -or
            ($value.StartsWith("'") -and $value.EndsWith("'"))) {
            $value = $value.Substring(1, $value.Length - 2)
        }
    }

    [Environment]::SetEnvironmentVariable($name, $value, "Process")
}

$env:ASPNETCORE_ENVIRONMENT = "Development"

Write-Host "Environment loaded successfully."

$project = ".\src\SocialNetwork.Api\SocialNetwork.Api.csproj"
$apiDirectory = Join-Path $PSScriptRoot "src\SocialNetwork.Api"
$dll = ".\bin\Debug\net8.0\SocialNetwork.Api.dll"

Write-Host "Building backend..."

dotnet build $project --no-restore -p:CustomAfterMicrosoftCommonTargets=

if ($LASTEXITCODE -ne 0) {
    throw "Backend build failed."
}

Write-Host "Starting backend..."

Push-Location $apiDirectory
try {
    dotnet $dll --urls http://localhost:5201
}
finally {
    Pop-Location
}
