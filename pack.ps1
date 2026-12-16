# -Notes: a markdown file of release notes, shown in the app's "What's new"
param([string]$Version = (Get-Date -Format 'yyMMdd'), [string]$Notes)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
if ($Version -notmatch '^\d{6}(\.[1-9]\d*)?$') { throw 'The version is the release date as YYMMDD, or YYMMDD.N for a later release the same day.' }
$packVersion = if ($Version.Contains('.')) { "$Version.0" } else { "$Version.0.0" }
Remove-Item -Recurse -Force publish -ErrorAction SilentlyContinue
dotnet test tests\ResearchArchitect.Tests -nologo -v q
if ($LASTEXITCODE) { throw 'Tests failed.' }
dotnet publish src\ResearchArchitect -c Release -r win-x64 --self-contained -p:InformationalVersion=$Version -o publish -nologo -v q
if ($LASTEXITCODE) { throw 'Publish failed.' }
$notesArgs = if ($Notes) { @('--releaseNotes', (Resolve-Path $Notes).Path) } else { @() }
vpk pack --packId ResearchArchitect --packVersion $packVersion --packDir publish --mainExe ResearchArchitect.exe --packTitle 'Research Architect' --packAuthors Cruesoe -o Releases @notesArgs
if ($LASTEXITCODE) { throw 'Packing failed.' }
Get-ChildItem Releases -Filter "*Setup.exe" | Select-Object Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB) } }
