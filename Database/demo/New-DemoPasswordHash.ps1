<#
.SYNOPSIS
    Prints an ASP.NET Core Identity password hash for DEMO_SeedData.sql.

.DESCRIPTION
    The demo seed script stores no password. Run this, type the password the demo users should sign in
    with, and pass the printed hash to the seed script as the DemoPasswordHash variable (it is printed
    without the trailing '==', which sqlcmd -v can't accept; the seed script adds it back). The format is
    Identity V3 (PBKDF2-HMACSHA512, 100,000 iterations, random 16-byte salt), the same as the API
    writes, so the demo users sign in like any other account. The password is never written to disk.
    Works in Windows PowerShell 5.1 and PowerShell 7.

.EXAMPLE
    .\Database\demo\New-DemoPasswordHash.ps1
#>
[CmdletBinding()]
param(
    [SecureString] $Password
)

$ErrorActionPreference = 'Stop'

if (-not $Password) {
    $Password = Read-Host -AsSecureString 'Demo password (at least 8 characters, with upper and lower case letters and a digit)'
    $again = Read-Host -AsSecureString 'Type it again'
}

$bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($Password)
try {
    $plain = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr)
}
finally {
    [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)
}

if ($again) {
    $bstr2 = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($again)
    try {
        $plainAgain = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr2)
    }
    finally {
        [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr2)
    }
    if ($plain -cne $plainAgain) {
        throw 'The two passwords are different. Nothing was printed.'
    }
}

if ($plain.Length -lt 8 -or $plain -cnotmatch '[a-z]' -or $plain -cnotmatch '[A-Z]' -or $plain -notmatch '\d') {
    throw 'Please use at least 8 characters with upper and lower case letters and a digit (the same rules as sign-up).'
}

function ConvertTo-BigEndian([uint32] $value) {
    $bytes = [BitConverter]::GetBytes($value)
    if ([BitConverter]::IsLittleEndian) { [Array]::Reverse($bytes) }
    return , $bytes
}

$iterations = 100000
$salt = New-Object byte[] 16
$rng = [Security.Cryptography.RandomNumberGenerator]::Create()
try { $rng.GetBytes($salt) } finally { $rng.Dispose() }

$kdf = New-Object Security.Cryptography.Rfc2898DeriveBytes($plain, $salt, $iterations, [Security.Cryptography.HashAlgorithmName]::SHA512)
try { $subkey = $kdf.GetBytes(32) } finally { $kdf.Dispose() }

# Identity V3 layout: 0x01 | PRF (2 = HMACSHA512) | iteration count | salt length | salt | subkey, integers big-endian.
$blob = [byte[]] (@([byte] 1) + (ConvertTo-BigEndian 2) + (ConvertTo-BigEndian $iterations) + (ConvertTo-BigEndian $salt.Length) + $salt + $subkey)
# Printed without its fixed '==' ending: sqlcmd -v can't take '=' in a value. DEMO_SeedData.sql adds it back.
[Convert]::ToBase64String($blob).TrimEnd('=')
