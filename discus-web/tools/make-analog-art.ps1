# Redraws public\art from Disctop's analog drawing code (DiscusDesktop next to this folder, branch ui-round2).
param([string]$Desktop = "$PSScriptRoot\..\..\DiscusDesktop", [string]$Ref = "ui-round2", [string]$Scale = "3")
$ErrorActionPreference = "Stop"
$tmp = Join-Path ([IO.Path]::GetTempPath()) "discus-analog-art"
if (Test-Path $tmp) { Remove-Item -Recurse -Force $tmp }
New-Item -ItemType Directory -Force $tmp | Out-Null
git -C $Desktop archive $Ref -o "$tmp\core.tar" src/DiscusDesktop.Core
tar -xf "$tmp\core.tar" -C $tmp
Copy-Item "$PSScriptRoot\analog-art\Program.cs" $tmp
Set-Content "$tmp\art.csproj" -Encoding utf8 @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup>
  <ItemGroup><Compile Include="Program.cs" /><ProjectReference Include="src\DiscusDesktop.Core\DiscusDesktop.Core.csproj" /></ItemGroup>
</Project>
'@
dotnet run --project "$tmp\art.csproj" -c Release -- "$PSScriptRoot\..\public\art" $Scale
Remove-Item -Recurse -Force $tmp
