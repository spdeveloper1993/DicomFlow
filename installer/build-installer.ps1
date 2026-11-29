# Builds the Dicom Flow installers (default output folder: Publish\):
#   DicomFlow-Setup-<version>.exe   complete setup: installs the Visual C++ runtime if needed, then Dicom Flow
#   DicomFlow-Setup-<version>.msi   MSI only (for software distribution; the VC++ runtime must already be present)
#
# Steps: publish DicomFlow.exe -> [sign] -> MSI -> [sign] -> setup bundle -> [sign engine + bundle]
#
# CODE SIGNING (needed so Windows Smart App Control / SmartScreen trust Dicom Flow). Choose ONE:
#   1. Certificate in the Windows certificate store (incl. USB tokens from DigiCert, Sectigo, ...):
#        .\build-installer.ps1 -CertThumbprint 0123ABCD...             (add -MachineStore if in LocalMachine\My)
#   2. PFX file:
#        $env:DICOMFLOW_SIGN_PFX_PASSWORD = '...'; .\build-installer.ps1 -PfxPath C:\certs\codesign.pfx
#   3. Azure Trusted Signing:
#        .\build-installer.ps1 -TrustedSigningDlib <path>\Azure.CodeSigning.Dlib.dll -TrustedSigningMetadata metadata.json
#   The same values can be given as environment variables DICOMFLOW_SIGN_THUMBPRINT / DICOMFLOW_SIGN_PFX /
#   DICOMFLOW_SIGN_PFX_PASSWORD / DICOMFLOW_TRUSTED_SIGNING_DLIB / DICOMFLOW_TRUSTED_SIGNING_METADATA.
#   Without any of them the build is UNSIGNED (a warning is shown); -RequireSigning turns that into an error.
#   signtool.exe is taken from the Windows SDK, or downloaded once from Microsoft's NuGet package.
#
# One-time setup on a build PC (needs the .NET 8 SDK):
#   dotnet tool install --global wix --version 5.0.2
#   wix extension add -g WixToolset.UI.wixext/5.0.2
#   wix extension add -g WixToolset.BootstrapperApplications.wixext/5.0.2
#   wix extension add -g WixToolset.Util.wixext/5.0.2
param(
    [string]$CertThumbprint = $env:DICOMFLOW_SIGN_THUMBPRINT,
    [switch]$MachineStore,
    [string]$PfxPath = $env:DICOMFLOW_SIGN_PFX,
    [string]$PfxPassword = $env:DICOMFLOW_SIGN_PFX_PASSWORD,
    [string]$TrustedSigningDlib = $env:DICOMFLOW_TRUSTED_SIGNING_DLIB,
    [string]$TrustedSigningMetadata = $env:DICOMFLOW_TRUSTED_SIGNING_METADATA,
    [string]$TimestampUrl = "http://timestamp.digicert.com",
    [switch]$RequireSigning,
    [string]$OutDir
)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot "..")
$proj = Join-Path $root "DicomFlow\DicomFlow.csproj"
$publish = if ($OutDir) { $OutDir } else { Join-Path $root "Publish" }
$icon = Join-Path $root "DicomFlow\Assets\DicomFlow.ico"
$logo = Join-Path $root "DicomFlow\Assets\DicomFlow-64.png"
$env:Path += ";$env:USERPROFILE\.dotnet\tools"

$version = ([xml](Get-Content $proj)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
Write-Host "Dicom Flow $version"

# ------------------------------------------------------------------ code signing helpers
$signMode = if ($CertThumbprint) { 'thumbprint' } elseif ($PfxPath) { 'pfx' } elseif ($TrustedSigningDlib) { 'trusted' } else { $null }
if (-not $signMode) {
    if ($RequireSigning) { throw "-RequireSigning: no certificate given (see the CODE SIGNING notes at the top of this script)" }
    Write-Warning "No code-signing certificate configured - building UNSIGNED installers. Smart App Control / SmartScreen may block them."
}

function Get-SignTool {
    $sdk = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue |
        Sort-Object { [version]($_.Directory.Parent.Name) } -Descending | Select-Object -First 1
    if ($sdk) { return $sdk.FullName }
    # Fallback: Microsoft's official NuGet package with the Windows SDK build tools (downloaded once, cached)
    $pkgVer = "10.0.22621.3233"
    $dir = Join-Path $PSScriptRoot "tools\sdk-buildtools-$pkgVer"
    $tool = Get-ChildItem "$dir\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $tool) {
        Write-Host "Downloading signtool (Microsoft.Windows.SDK.BuildTools $pkgVer from nuget.org) ..."
        New-Item -ItemType Directory -Force $dir | Out-Null
        $zip = Join-Path $dir "package.zip"
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        Invoke-WebRequest "https://www.nuget.org/api/v2/package/Microsoft.Windows.SDK.BuildTools/$pkgVer" -OutFile $zip -UseBasicParsing
        Expand-Archive $zip -DestinationPath $dir -Force
        Remove-Item $zip
        $tool = Get-ChildItem "$dir\bin\*\x64\signtool.exe" | Select-Object -First 1
    }
    $sig = Get-AuthenticodeSignature $tool.FullName
    if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation') {
        throw "signtool.exe is not validly signed by Microsoft: $($tool.FullName)"
    }
    return $tool.FullName
}

$signtool = if ($signMode) { Get-SignTool } else { $null }

function Sign-File([string]$path, [string]$description) {
    if (-not $signMode) { return }
    $a = @('sign', '/fd', 'sha256', '/tr', $TimestampUrl, '/td', 'sha256', '/d', $description)
    switch ($signMode) {
        'thumbprint' { $a += @('/sha1', $CertThumbprint); if ($MachineStore) { $a += '/sm' } }
        'pfx'        { $a += @('/f', $PfxPath); if ($PfxPassword) { $a += @('/p', $PfxPassword) } }
        'trusted'    { $a += @('/dlib', $TrustedSigningDlib, '/dmdf', $TrustedSigningMetadata) }
    }
    for ($try = 1; ; $try++) {                     # timestamp servers are occasionally busy: retry
        $out = & $signtool @a $path 2>&1
        if ($LASTEXITCODE -eq 0) { break }
        if ($try -ge 3) { $out | ForEach-Object { "$_" }; throw "signing failed: $path" }
        Start-Sleep -Seconds (5 * $try)
    }
    Write-Host "  signed: $(Split-Path $path -Leaf)"
}

# ------------------------------------------------------------------ Visual C++ runtime (embedded in the setup)
$vcRedist = Join-Path $PSScriptRoot "redist\vc_redist.x64.exe"
if (-not (Test-Path $vcRedist)) {
    Write-Host "Downloading vc_redist.x64.exe from Microsoft ..."
    New-Item -ItemType Directory -Force (Split-Path $vcRedist) | Out-Null
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest -Uri "https://aka.ms/vs/17/release/vc_redist.x64.exe" -OutFile $vcRedist -UseBasicParsing
}
$sig = Get-AuthenticodeSignature $vcRedist
if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation') {
    throw "vc_redist.x64.exe is not validly signed by Microsoft - delete installer\redist\vc_redist.x64.exe and rebuild"
}
$vcVersion = [version](Get-Item $vcRedist).VersionInfo.FileVersion
$vcBld = $vcVersion.Build
Write-Host "Bundling Visual C++ runtime $vcVersion (installed if Bld < $vcBld)"

# ------------------------------------------------------------------ application
Write-Host "Publishing DicomFlow.exe ..."
dotnet publish $proj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o $publish -v q
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }
Sign-File (Join-Path $publish "DicomFlow.exe") "Dicom Flow"

& (Join-Path $PSScriptRoot "make-installer-art.ps1") | Out-Null

# ------------------------------------------------------------------ MSI
$msi = Join-Path $publish "DicomFlow-Setup-$version.msi"
Write-Host "Building $msi ..."
wix build (Join-Path $PSScriptRoot "DicomFlow.wxs") -arch x64 -ext WixToolset.UI.wixext `
    -d "Version=$version" -d "PublishDir=$publish" -d "ArtDir=$PSScriptRoot" -d "IconFile=$icon" -o $msi 2>&1 | ForEach-Object { "$_" }
if ($LASTEXITCODE -ne 0) { throw "wix build (MSI) failed (see messages above)" }
Sign-File $msi "Dicom Flow $version"

# ------------------------------------------------------------------ complete setup (bundle)
$exe = Join-Path $publish "DicomFlow-Setup-$version.exe"
Write-Host "Building $exe ..."
wix build (Join-Path $PSScriptRoot "Bundle.wxs") -arch x64 -ext WixToolset.BootstrapperApplications.wixext -ext WixToolset.Util.wixext `
    -d "Version=$version" -d "Msi=$msi" -d "VcRedist=$vcRedist" -d "VcRedistBld=$vcBld" `
    -d "ArtDir=$PSScriptRoot" -d "IconFile=$icon" -d "LogoFile=$logo" -o $exe 2>&1 | ForEach-Object { "$_" }
if ($LASTEXITCODE -ne 0) { throw "wix build (bundle) failed (see messages above)" }

if ($signMode) {
    # A WiX bundle contains an inner engine that runs elevated: detach it, sign it, reattach, then sign the bundle.
    $engine = Join-Path $publish "engine.exe"
    wix burn detach $exe -engine $engine 2>&1 | ForEach-Object { "$_" }
    if ($LASTEXITCODE -ne 0) { throw "wix burn detach failed" }
    Sign-File $engine "Dicom Flow Setup"
    wix burn reattach $exe -engine $engine -o $exe 2>&1 | ForEach-Object { "$_" }
    if ($LASTEXITCODE -ne 0) { throw "wix burn reattach failed" }
    Remove-Item $engine
    Sign-File $exe "Dicom Flow Setup $version"
}

Remove-Item (Join-Path $publish "*.wixpdb") -ErrorAction SilentlyContinue
Get-Item $exe, $msi, (Join-Path $publish "DicomFlow.exe") | Select-Object Name, @{n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } },
    @{n = 'Signature'; e = { $s = Get-AuthenticodeSignature $_.FullName; if ($s.SignerCertificate) { "$($s.Status): $($s.SignerCertificate.Subject)" } else { 'not signed' } } } |
    Format-Table -AutoSize | Out-String -Width 200
