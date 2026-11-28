#requires -Version 5.1
<#
.SYNOPSIS
Creates a dedicated self-signed ConfigVault encryption certificate on Windows.
.DESCRIPTION
Requires OpenSSL on PATH. Creates a new, access-restricted directory containing
certificate.pem, private-key.pem and an empty keyring directory. Never overwrites
an existing directory or installs certificates into Windows certificate stores.
This certificate is for key-ring encryption, not HTTPS.
.PARAMETER DevelopmentUnrestricted
Development only: inherit the parent directory's permissions without setting ACLs.
The unencrypted private key can be read by anyone with inherited file access.
.EXAMPLE
.\build\New-ConfigVaultEncryptionCertificate.ps1 -OutputDirectory C:\ProgramData\Andor\ConfigVault -ServiceAccount 'NT SERVICE\ConfigVault'
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string] $OutputDirectory,

    [ValidateNotNullOrEmpty()]
    [string] $ServiceAccount,

    [ValidateRange(1, 3650)]
    [int] $ValidityDays = 1095,

    [ValidateSet(3072, 4096)]
    [int] $KeySize = 3072,

    [ValidateNotNullOrEmpty()]
    [string] $OpenSslPath = 'openssl',

    [switch] $DevelopmentUnrestricted
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ($env:OS -ne 'Windows_NT') {
    throw 'This script configures Windows NTFS permissions and must run on Windows.'
}

$openssl = Get-Command -Name $OpenSslPath -CommandType Application -ErrorAction Stop
$directory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if (Test-Path -LiteralPath $directory) {
    throw 'The output directory already exists. Use a new directory; existing vault keys must never be replaced.'
}
$parent = Split-Path -Path $directory -Parent
if (-not (Test-Path -LiteralPath $parent -PathType Container)) {
    throw 'The parent directory must already exist and have trusted ownership and permissions.'
}
$parentItem = Get-Item -LiteralPath $parent
if (($parentItem.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
    throw 'The parent directory must not be a symbolic link or junction.'
}

$currentSid = [Security.Principal.WindowsIdentity]::GetCurrent().User
$systemSid = [Security.Principal.SecurityIdentifier]::new('S-1-5-18')
$serviceSid = $null
if ($ServiceAccount -and -not $DevelopmentUnrestricted) {
    $account = [Security.Principal.NTAccount]::new($ServiceAccount)
    $serviceSid = $account.Translate([Security.Principal.SecurityIdentifier])
}

$acl = [Security.AccessControl.DirectorySecurity]::new()
$acl.SetAccessRuleProtection($true, $false)
$acl.SetOwner($currentSid)
$inheritance = [Security.AccessControl.InheritanceFlags]'ContainerInherit, ObjectInherit'
$propagation = [Security.AccessControl.PropagationFlags]::None
$allow = [Security.AccessControl.AccessControlType]::Allow
foreach ($sid in @($currentSid, $systemSid)) {
    $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new(
        $sid, [Security.AccessControl.FileSystemRights]::FullControl, $inheritance, $propagation, $allow))
}
if ($serviceSid -and $serviceSid -ne $currentSid -and $serviceSid -ne $systemSid) {
    $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new(
        $serviceSid, [Security.AccessControl.FileSystemRights]::ReadAndExecute, $inheritance, $propagation, $allow))
}

$null = New-Item -Path $directory -ItemType Directory -ErrorAction Stop
if ($DevelopmentUnrestricted) {
    Write-Warning 'DEVELOPMENT ONLY: permissions are inherited, not restricted. The private key is unencrypted; do not use this directory for production secrets.'
}
else {
    # Apply permissions before OpenSSL writes any private material.
    Set-Acl -LiteralPath $directory -AclObject $acl
}
$certificatePath = Join-Path $directory 'certificate.pem'
$privateKeyPath = Join-Path $directory 'private-key.pem'
$keyRingPath = Join-Path $directory 'keyring'
$null = New-Item -Path $keyRingPath -ItemType Directory
if ($serviceSid -and $serviceSid -ne $currentSid -and $serviceSid -ne $systemSid) {
    $keyRingAcl = Get-Acl -LiteralPath $keyRingPath
    $keyRingAcl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new(
        $serviceSid, [Security.AccessControl.FileSystemRights]::Modify, $inheritance, $propagation, $allow))
    Set-Acl -LiteralPath $keyRingPath -AclObject $keyRingAcl
}

try {
    # Windows PowerShell treats native stderr progress as ErrorRecords.
    $previousPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        $generationOutput = & $openssl.Source req -x509 -newkey "rsa:$KeySize" -sha256 -nodes `
            -days $ValidityDays -subj '/CN=ConfigVaultEncryption' `
            -addext 'basicConstraints=critical,CA:FALSE' `
            -addext 'keyUsage=critical,keyEncipherment' `
            -keyout $privateKeyPath -out $certificatePath 2>&1
        $generationExitCode = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $previousPreference }
    if ($generationExitCode -ne 0) {
        throw "OpenSSL certificate generation failed: $($generationOutput -join [Environment]::NewLine)"
    }

    $certificate = [Security.Cryptography.X509Certificates.X509Certificate2]::new($certificatePath)
    try {
        $rsa = [Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPublicKey($certificate)
        try {
            if ($null -eq $rsa -or $rsa.KeySize -lt 3072 -or $certificate.NotAfter -le (Get-Date)) {
                throw 'The generated certificate does not satisfy ConfigVault requirements.'
            }
        }
        finally {
            if ($rsa) { $rsa.Dispose() }
        }
        $thumbprint = $certificate.Thumbprint
        $expiresAt = $certificate.NotAfter.ToUniversalTime()
    }
    finally { $certificate.Dispose() }
}
catch {
    throw "Certificate creation did not complete. Inspect the output directory before retrying with a new path. $($_.Exception.Message)"
}

Write-Warning 'Back up the certificate, private key, key ring and vault database together. Do not regenerate keys for an existing vault.'
if (-not $ServiceAccount -and -not $DevelopmentUnrestricted) {
    Write-Warning 'Only the current Windows account and SYSTEM have access. Specify -ServiceAccount if the vault runs under another account.'
}

$configurationJson = [ordered]@{
    ConfigVault = [ordered]@{
        Encryption = [ordered]@{
            CertificatePath = $certificatePath
            PrivateKeyPath = $privateKeyPath
            KeyRingPath = $keyRingPath
        }
    }
} | ConvertTo-Json -Depth 4
Write-Host ''
Write-Host 'Copy these settings into Src\Administrations\Configurations\Andor.ConfigVault.Service\appsettings.Development.json (ignored by Git):'
Write-Host $configurationJson
Write-Host ''

[pscustomobject]@{
    CertificatePath = $certificatePath
    PrivateKeyPath = $privateKeyPath
    KeyRingPath = $keyRingPath
    Thumbprint = $thumbprint
    ExpiresAtUtc = $expiresAt
}
