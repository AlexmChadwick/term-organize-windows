#Requires -RunAsAdministrator
# Self-signed test build. This is not a Microsoft Store release.
# Imports TermOrganize-Test.cer into LocalMachine\TrustedPeople, installs the
# Windows App Runtime package for this PC, then installs the app MSIX.

$ErrorActionPreference = 'Stop'
Write-Host 'Term Organize is unofficial. Not affiliated with Northeastern University or Sandbox.'

$arch = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString().ToLowerInvariant()
if ($arch -notin 'x64', 'arm64') {
    throw "Unsupported Windows architecture: $arch."
}

function Get-InstallerFile([string]$pattern) {
    $files = @(Get-ChildItem -LiteralPath $PSScriptRoot -File -Filter $pattern)
    if ($files.Count -ne 1) {
        throw "Expected one $pattern next to this script, found $($files.Count). Put one build in a separate folder."
    }
    return $files[0]
}

$cer = Get-InstallerFile 'TermOrganize-Test.cer'
$msix = Get-InstallerFile "TermOrganize-*-win-$arch.msix"
$runtime = Get-InstallerFile "Microsoft.WindowsAppRuntime.1.8-win-$arch.msix"

# Check for a mixed download before making a machine-wide trust change.
$cert = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new($cer.FullName)
$signature = Get-AuthenticodeSignature -LiteralPath $msix.FullName
if ($cert.Subject -cne 'CN=Term Organize' -or $signature.SignerCertificate.Thumbprint -ne $cert.Thumbprint) {
    throw 'The test certificate does not match the Term Organize package signer.'
}
$runtimeSignature = Get-AuthenticodeSignature -LiteralPath $runtime.FullName
if ($runtimeSignature.Status -ne 'Valid' -or $runtimeSignature.SignerCertificate.Subject -notlike 'CN=Microsoft Corporation,*') {
    throw 'Expected a Microsoft-signed Windows App Runtime package.'
}

Write-Host "Importing the test certificate into LocalMachine\TrustedPeople."
Import-Certificate -FilePath $cer.FullName -CertStoreLocation 'Cert:\LocalMachine\TrustedPeople' | Out-Null

Write-Host "Installing Windows App Runtime $($runtime.Name)."
try {
    Add-AppxPackage -Path $runtime.FullName
} catch {
    if ($_.Exception.Message -match '0x80073CFB|0x80073D06|higher version|already installed') {
        Write-Host "$($runtime.Name) is already installed."
    } else {
        throw
    }
}

Write-Host "Installing $($msix.Name)."
Add-AppxPackage -Path $msix.FullName -ForceUpdateFromAnyVersion
Write-Host "Installed. This build is signed with a self-signed test certificate, not a public store certificate."
