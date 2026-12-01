# Database diagnostics

This console utility performs PostgreSQL catalog and session `SELECT` queries only. The connection starts with `default_transaction_read_only=on` and every query runs in a transaction explicitly marked `READ ONLY`. It does not use EF migrations or modify application behavior.

From the repository root, load the existing `backend/.env` into this PowerShell process without displaying its contents, then run:

```powershell
Set-Location D:\social-network
Get-Content .\backend\.env | ForEach-Object {
    $line = $_.Trim()
    if ($line -and -not $line.StartsWith('#') -and $line -match '^([^=]+)=(.*)$') {
        [Environment]::SetEnvironmentVariable($matches[1].Trim(), $matches[2].Trim(), 'Process')
    }
}
dotnet run --project .\backend\tools\DatabaseDiagnostics\DatabaseDiagnostics.csproj
```

The loader puts `.env` entries into the current PowerShell process environment; the utility reads `ConnectionStrings__DefaultConnection` from that environment. The command does not echo the value. The utility deliberately suppresses provider exception details so a failed connection cannot print the connection string or server error text.
