
$ErrorActionPreference = "Stop"

Set-Location $PSScriptRoot

dotnet run `
    --project .\src\SocialNetwork.Api\SocialNetwork.Api.csproj `
    --no-launch-profile `
    --urls http://localhost:5201
