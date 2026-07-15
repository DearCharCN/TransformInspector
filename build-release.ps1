$ErrorActionPreference = "Stop"

$projectPath = Join-Path $PSScriptRoot "src\TransformInspector\TransformInspector.csproj"
$publishPath = Join-Path $PSScriptRoot "publish"

dotnet publish $projectPath `
    --configuration Release `
    --runtime win-x64 `
    --self-contained true `
    --output $publishPath `
    -p:DebugType=none `
    -p:DebugSymbols=false

Write-Host "Published to: $publishPath"
