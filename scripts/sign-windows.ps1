# Copyright (C) 2026 Term Organize contributors.
# SPDX-License-Identifier: AGPL-3.0-only
# Run from the checkout root on a disposable Windows runner. Never change root trust.
[CmdletBinding(DefaultParameterSetName = 'Release')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Test')]
    [ValidateSet('x64', 'arm64')]
    [string]$TestArchitecture,

    [Parameter(Mandatory, ParameterSetName = 'Release')]
    [ValidatePattern('^v[0-9]+\.[0-9]+\.[0-9]+$')]
    [string]$Tag
)
$ErrorActionPreference = 'Stop'
$testBuild = $PSCmdlet.ParameterSetName -eq 'Test'
$publisher = 'CN=Term Organize'

if (!$testBuild) {
    $hasKey = ![string]::IsNullOrEmpty($env:WINDOWS_SIGNING_PFX_BASE64)
    $hasPassword = ![string]::IsNullOrEmpty($env:WINDOWS_SIGNING_PFX_PASSWORD)
    if ($hasKey -ne $hasPassword) { throw 'Configure both Windows signing secrets or neither.' }
    if (!$hasKey) {
        Write-Warning 'Unsigned build only. No signed artifacts or GitHub draft will be created.'
        return
    }
}

$signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" |
    Sort-Object FullName -Descending | Select-Object -First 1
if (!$signtool) { throw 'SignTool was not found in the Windows SDK.' }

function Sign-AppFile([string]$Path) {
    $options = @('sign', '/fd', 'SHA256', '/sha1', $cert.Thumbprint)
    # DigiCert documents only the http RFC 3161 endpoint and SignTool rejects https /tr
    # values. The disposable test signature is timestamped too, so CI exercises this URL
    # before any tag is pushed. A timestamp failure fails the signing call above.
    $options += @('/tr', 'http://timestamp.digicert.com', '/td', 'SHA256')
    & $signtool.FullName @options $Path
    if ($LASTEXITCODE -ne 0) { throw "Signing failed for $Path." }
    if (!$testBuild) {
        & $signtool.FullName verify /pa /tw $Path
        if ($LASTEXITCODE -ne 0) { throw "Signature or timestamp verification failed for $Path." }
    }
    $signature = Get-AuthenticodeSignature -LiteralPath $Path
    if ($signature.SignerCertificate.Thumbprint -ne $cert.Thumbprint) {
        throw "Unexpected signer on $Path."
    }
}

$cert = $null
$pfx = Join-Path $env:RUNNER_TEMP ('{0}.pfx' -f [guid]::NewGuid())
try {
    if ($testBuild) {
        $architectures = @($TestArchitecture)
        $out = 'artifacts/installer'
        $label = 'ci'
        $cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject $publisher -CertStoreLocation 'Cert:\CurrentUser\My'
        New-Item -ItemType Directory $out | Out-Null
        Export-Certificate -Cert $cert -FilePath "$out/TermOrganize-Test.cer" | Out-Null
        Copy-Item scripts/install-test-cert.ps1 $out
    } else {
        $architectures = @('x64', 'arm64')
        $out = 'artifacts/release'
        $label = $Tag
        New-Item -ItemType Directory $out | Out-Null
        try {
            [IO.File]::WriteAllBytes($pfx, [Convert]::FromBase64String($env:WINDOWS_SIGNING_PFX_BASE64))
            $password = ConvertTo-SecureString $env:WINDOWS_SIGNING_PFX_PASSWORD -AsPlainText -Force
            $cert = Import-PfxCertificate -FilePath $pfx -CertStoreLocation 'Cert:\CurrentUser\My' -Password $password
        } finally {
            Remove-Item Env:WINDOWS_SIGNING_PFX_BASE64, Env:WINDOWS_SIGNING_PFX_PASSWORD
            if (Test-Path $pfx) { Remove-Item -Force $pfx }
        }
        if (@($cert).Count -ne 1 -or !$cert.HasPrivateKey -or $cert.Subject -cne $publisher -or
            $cert.Issuer -eq $cert.Subject -or !$cert.Verify()) {
            throw 'Expected one trusted code signing certificate with a private key and subject CN=Term Organize.'
        }
    }

    foreach ($arch in $architectures) {
        $source = "artifacts/unsigned-$arch"
        $runtime = "Microsoft.WindowsAppRuntime.1.8-win-$arch.msix"
        $signature = Get-AuthenticodeSignature -LiteralPath "$source/$runtime"
        if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notlike 'CN=Microsoft Corporation,*') {
            throw "Expected a Microsoft-signed runtime for $arch."
        }
        Copy-Item "$source/$runtime" $out

        $inputBase = "$source/TermOrganize-unsigned-win-$arch"
        $outputBase = "$out/TermOrganize-$label-win-$arch"
        Copy-Item "$inputBase.msix" "$outputBase.msix"
        Sign-AppFile "$outputBase.msix"

        $portable = Join-Path $env:RUNNER_TEMP "portable-$arch"
        [IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path "$inputBase.zip").Path, $portable)
        Sign-AppFile "$portable/TermOrganize.App.exe"
        [IO.Compression.ZipFile]::CreateFromDirectory($portable, (Join-Path $PWD "$outputBase.zip"))
    }
} finally {
    foreach ($item in @($cert)) {
        if ($item) { Remove-Item "Cert:\CurrentUser\My\$($item.Thumbprint)" -DeleteKey }
    }
}
