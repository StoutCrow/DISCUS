# Compiles the .hlsl files in src\DiscusDesktop.App\Effects\Visuals to the .ps files the app carries. Run it after changing one: a test
# fails while a .ps does not match its source. Uses the shader compiler that is part of Windows.
param([string]$Folder = (Join-Path (Split-Path (Split-Path $PSScriptRoot)) 'src\DiscusDesktop.App\Effects\Visuals'))
$ErrorActionPreference = 'Stop'
Add-Type -Path (Join-Path $PSScriptRoot 'Hlsl.cs')
foreach ($file in Get-ChildItem $Folder -Filter *.hlsl) {
    $code = [Hlsl]::Compile($file.FullName)
    [IO.File]::WriteAllBytes([IO.Path]::ChangeExtension($file.FullName, '.ps'), $code)
    "$($file.BaseName): $($code.Length) bytes"
}
