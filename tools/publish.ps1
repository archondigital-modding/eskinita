# Uploads Eskinita to Paradox Mods with the game's own uploader, ModPublisher. Settings: Mod/Properties/PublishConfiguration.xml.
# It uses the Paradox account that you last signed in to in the game, and never asks for a password.
#
#   publish.ps1 -Dll <Eskinita.dll>                       shows what would go up; uploads nothing
#   publish.ps1 -Dll <Eskinita.dll> -Command Publish      the first upload; writes the new number into the settings
#   publish.ps1 -Dll <Eskinita.dll> -Command NewVersion   a new version; first raise ModVersion and write a ChangeLog
#   publish.ps1 -Command Update                           only the page: text, pictures, who can see it
param([string]$Dll = "", [ValidateSet("Check", "Publish", "NewVersion", "Update")][string]$Command = "Check")
$ErrorActionPreference = "Stop"
$root = Join-Path (Split-Path -Parent $PSScriptRoot) "Mod"
$config = Join-Path $root "Properties/PublishConfiguration.xml"
[xml]$xml = Get-Content -Raw -Encoding UTF8 -LiteralPath $config
$p = $xml.Publish
$id = "$($p.ModId.Value)".Trim(); $access = "$($p.AccessLevel.Value)"; $problems = @()

if ($access -cnotin @("Private", "Unlisted", "Public")) { $problems += "AccessLevel must be Private, Unlisted or Public, not '$access'." }
if ($Command -eq "Publish" -and $id) { $problems += "It has number $id already. Use NewVersion or Update, or there will be two of them." }
if ($Command -in @("NewVersion", "Update") -and -not $id) { $problems += "ModId is empty. The first upload is 'Publish'." }
foreach ($picture in @($p.Thumbnail.Value) + @($p.Screenshot | ForEach-Object { $_.Value })) {
    if (-not $picture) { continue }
    $file = Join-Path $root $picture
    if (-not (Test-Path -LiteralPath $file)) { $problems += "Picture is missing: $picture" }
    elseif ((Get-Item -LiteralPath $file).Length -gt 2MB) { $problems += "Picture is over 2 MB: $picture" }
}
if ($Command -ne "Update") {
    if (-not $Dll -or -not (Test-Path -LiteralPath $Dll -PathType Leaf)) { $problems += "Give the built file: -Dll <path of Eskinita.dll>" }
    else {
        $built = [Diagnostics.FileVersionInfo]::GetVersionInfo((Resolve-Path -LiteralPath $Dll).ProviderPath).ProductVersion -replace '\+.*$', ''
        if ($built -ne $p.ModVersion.Value) { $problems += "Eskinita.dll is version $built, the settings say $($p.ModVersion.Value)." }
    }
}
if ($problems) { $problems | ForEach-Object { Write-Host "STOP: $_" -ForegroundColor Red }; exit 1 }
Write-Host "$($p.DisplayName.Value) $($p.ModVersion.Value), $access, $(@($p.Screenshot | Where-Object { $_.Value }).Count) screenshots"
if ($Command -eq "Check") { Write-Host "All good. Nothing was uploaded."; exit 0 }

$publisher = $env:CSII_MODPUBLISHERPATH
if (-not $publisher) { $publisher = [Environment]::GetEnvironmentVariable('CSII_MODPUBLISHERPATH', 'User') }
if (-not $publisher -or -not (Test-Path -LiteralPath $publisher)) { Write-Host "STOP: ModPublisher was not found. In the game, open Options > Modding and install the toolchain, then open a new window and try again." -ForegroundColor Red; exit 1 }
$content = Join-Path ([IO.Path]::GetTempPath()) ("Eskinita-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $content | Out-Null
try {
    if ($Dll) { Copy-Item -LiteralPath $Dll -Destination (Join-Path $content "Eskinita.dll") }
    Push-Location -LiteralPath $root   # the pictures are given from here
    try { $out = & $publisher $Command $config -c $content -v 2>&1 | ForEach-Object { "$_" }; $code = $LASTEXITCODE } finally { Pop-Location }
}
finally { Remove-Item -LiteralPath $content -Recurse -Force }
$out | ForEach-Object { Write-Host $_ }
$found = $out | Select-String -Pattern 'Mod published with Id=(\d+)' | Select-Object -Last 1
if ($Command -eq "Publish" -and $found) {
    $id = $found.Matches[0].Groups[1].Value
    $text = [IO.File]::ReadAllText($config) -replace '<ModId Value="" />', "<ModId Value=`"$id`" />"
    [IO.File]::WriteAllText($config, $text, (New-Object Text.UTF8Encoding $false))
    Write-Host "Number $id is now in PublishConfiguration.xml: commit it." -ForegroundColor Green
}
exit $code
