# Copies the latest viewer packages (built with `npm run pack:packages` at the repository root) into examples/packages,
# then reinstalls them in the React and Angular clients.
$root = Split-Path $PSScriptRoot -Parent
$target = Join-Path $PSScriptRoot 'packages'
New-Item -ItemType Directory -Force $target | Out-Null
Copy-Item "$root\dist\angular\angular-my-report-*.tgz", "$root\dist\react\react-my-report-*.tgz", "$root\dist\elements\elements-my-report-*.tgz" $target -Force
foreach ($client in 'React\client', 'Angular\client') {
    Push-Location (Join-Path $PSScriptRoot $client)
    npm install
    Pop-Location
}
