<#
Monta o UDV 2000: publica os dois programas, junta o código-fonte e as licenças e cria o instalador.
  .\montar.ps1            deixa tudo em saida\ (programa\ pronto para usar e UDV2000-Setup.exe)
  .\montar.ps1 -Debug2    versão de testes
#>
param([string]$Saida = "$PSScriptRoot\saida", [switch]$Debug2)
$ErrorActionPreference = 'Stop'; Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$raiz = $PSScriptRoot; $conf = if ($Debug2) { 'Debug' } else { 'Release' }
if (Test-Path $Saida) { Remove-Item $Saida -Recurse -Force }
$prog = "$Saida\programa"; $esp = "$prog\Espelhamento"; New-Item -ItemType Directory -Force $esp | Out-Null
function Publish-Projeto($projeto, $destino) {
  $r = dotnet publish $projeto -c $conf -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o $destino
  if ($LASTEXITCODE) { $r | Select-String 'error'; throw "não compilou: $projeto" }
}
Publish-Projeto "$raiz\src\App" $prog
Publish-Projeto "$raiz\udv-espelho\app" $esp

# O código entregue é o mesmo que acabou de ser compilado.
function Add-Pasta($zip, $pasta, $prefixo) {
  Get-ChildItem $pasta -Recurse -File | Where-Object { $_.FullName -notmatch '\\(bin|obj|__pycache__|publicado)\\' } | ForEach-Object {
    $n = $prefixo + $_.FullName.Substring($pasta.Length).TrimStart('\').Replace('\', '/')
    [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $_.FullName, $n, 'Optimal') }
}
$z = [IO.Compression.ZipFile]::Open("$esp\codigo-fonte.zip", 'Create'); try { Add-Pasta $z "$raiz\udv-espelho" 'udv-espelho/' } finally { $z.Dispose() }
Copy-Item "$raiz\udv-espelho\LICENSE" "$esp\LICENSE.txt"; Copy-Item "$raiz\udv-espelho\README.md" "$esp\LEIA-ME.txt"
$txt = Get-ChildItem "$raiz\licencas" -Filter *.txt | Sort-Object Name | ForEach-Object { if ($_.Name -ne '00-leia.txt') { "`r`n" + ('=' * 78) + "`r`n$($_.BaseName)`r`n" + ('=' * 78) + "`r`n" }; [IO.File]::ReadAllText($_.FullName) }
[IO.File]::WriteAllText("$prog\LICENCAS.txt", ($txt -join "`r`n"), (New-Object Text.UTF8Encoding $true))

# Instalador = programa + zip do resto + tamanho do zip + marca (veja Pacote.cs)
$pac = "$Saida\pacote.zip"
$z = [IO.Compression.ZipFile]::Open($pac, 'Create')
try { Add-Pasta $z $esp 'Espelhamento/'; [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z, "$prog\LICENCAS.txt", 'LICENCAS.txt') } finally { $z.Dispose() }
$s = [IO.File]::Create("$Saida\UDV2000-Setup.exe")
try {
  foreach ($a in "$prog\GerenciadorIPhone.exe", $pac) { $f = [IO.File]::OpenRead($a); try { $f.CopyTo($s) } finally { $f.Dispose() } }
  $b = [BitConverter]::GetBytes([long](Get-Item $pac).Length) + [Text.Encoding]::ASCII.GetBytes('UDV2000-PACOTE-1'); $s.Write($b, 0, $b.Length)
} finally { $s.Dispose() }
Remove-Item $pac
Get-ChildItem $Saida -Recurse -File | Select-Object @{n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }, FullName | Format-Table -AutoSize | Out-String -Width 200
