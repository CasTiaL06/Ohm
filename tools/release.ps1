# Gera um pacote local do Ohm com Velopack.
#
#   powershell -File tools\release.ps1 teste      # Ohm Test, o padrao
#   powershell -File tools\release.ps1 main       # o Ohm de uso diario
#   powershell -File tools\release.ps1 main -Versao 1.2.0
#
# Sem -Versao, incrementa o ultimo numero do pacote local.
# O instalador fica em releases\<canal>\<id>-win-Setup.exe.
param(
    [Parameter(Position = 0)][ValidateSet('main', 'teste', 'publicar')][string]$Canal = 'teste',
    [string]$Versao
)
$ErrorActionPreference = 'Stop'

if ($Canal -eq 'publicar') {
    throw 'Ohm nao tem um repositorio de publicacao configurado.'
}
$root   = Split-Path $PSScriptRoot -Parent
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$teste  = $Canal -eq 'teste'
$packId = if ($teste) { 'OhmTest' } else { 'OhmApp' }   # sem o nome do dono no download (2026-11-12)
$exe    = if ($teste) { 'OhmTest.exe' } else { 'Ohm.exe' }
$title  = if ($teste) { 'Ohm Test' } else { 'Ohm' }
$out    = Join-Path $root "releases\$Canal"
$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') + '\'
$pub = [IO.Path]::GetFullPath((Join-Path $tempRoot ("ohm-publish-" + [Guid]::NewGuid().ToString("N"))))
if (!$pub.StartsWith($tempRoot, [StringComparison]::OrdinalIgnoreCase)) { throw 'Pasta temporaria invalida.' }

if (-not $Versao) {
    $last = Get-ChildItem $out -Filter "$packId-*-full.nupkg" -ErrorAction SilentlyContinue |
        ForEach-Object { if ($_.Name -match '-(\d+\.\d+\.\d+)-') { [version]$Matches[1] } } |
        Sort-Object -Descending | Select-Object -First 1
    $Versao = if ($last) { "$($last.Major).$($last.Minor).$($last.Build + 1)" } else { '0.1.0' }
}
Write-Host "== $title $Versao ==" -ForegroundColor Cyan

& $dotnet publish (Join-Path $root 'src\BatteryTray') -c Release -nologo -v q `
    "-p:JouleChannel=$Canal" "-p:Version=$Versao" "-p:JouleTestFeed=$(Join-Path $root 'releases\teste')" -o $pub
if ($LASTEXITCODE) { throw "dotnet publish falhou ($LASTEXITCODE)" }

Push-Location $root   # o vpk e' ferramenta local (.config\dotnet-tools.json)
try {
    & $dotnet tool run vpk -- pack --runtime win-x64 --packId $packId --packVersion $Versao --packDir $pub `
        --mainExe $exe --packTitle $title --packAuthors 'Ohm' `
        --icon (Join-Path $root 'src\BatteryTray\ohm.ico') --shortcuts StartMenuRoot --outputDir $out
    if ($LASTEXITCODE) { throw "vpk pack falhou ($LASTEXITCODE)" }
} finally { Pop-Location; Remove-Item -LiteralPath $pub -Recurse -Force -ErrorAction SilentlyContinue }

# Impressao digital (camada de seguranca, 2026-11-12): vai na pagina da versao, para quem baixa conferir que o arquivo nao foi trocado.
$sums = Get-ChildItem $out -File | Where-Object { $_.Name -eq "$packId-win-Setup.exe" -or $_.Name -eq "$packId-$Versao-full.nupkg" } |
    ForEach-Object { "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower())  $($_.Name)" }
$sums | Set-Content (Join-Path $out "SHA256SUMS-$Versao.txt") -Encoding ascii
$sums | ForEach-Object { Write-Host "SHA-256  $_" }
Write-Host "Publicado em $out" -ForegroundColor Green
