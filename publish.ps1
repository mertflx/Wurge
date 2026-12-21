# Builds dist\Wurge.exe and dist\wurge-cli.exe. Both run without .NET installed.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
foreach ($project in 'Wurge.App', 'Wurge.Cli') {
    dotnet publish "src/$project" -c Release -r win-x64 --self-contained -o dist --nologo -v q `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none
    if ($LASTEXITCODE) { throw "$project failed" }
}
Remove-Item dist\*.xml
Get-ChildItem dist | Select-Object Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }
