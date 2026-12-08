[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[0-9A-Fa-f]{40}$')][string]$CertificateThumbprint,
    [Parameter(Mandatory)][string]$SignToolPath,
    [Parameter(Mandatory)][string]$InnoCompilerPath,
    [Parameter(Mandatory)][uri]$TimestampUrl,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'release\signed')
)

$ErrorActionPreference = 'Stop'
if (-not $TimestampUrl.IsAbsoluteUri -or $TimestampUrl.Scheme -ne 'https' -or $TimestampUrl.UserInfo) {
    throw 'Use an HTTPS RFC 3161 timestamp endpoint without embedded credentials.'
}
$cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert |
    Where-Object { $_.Thumbprint -eq $CertificateThumbprint } |
    Select-Object -First 1
if (-not $cert -or -not $cert.HasPrivateKey -or (Get-Date) -lt $cert.NotBefore -or (Get-Date) -ge $cert.NotAfter) {
    throw 'A current code-signing certificate with its private key is required in CurrentUser\My.'
}
$chain = [Security.Cryptography.X509Certificates.X509Chain]::new()
try {
    $chain.ChainPolicy.ApplicationPolicy.Add([Security.Cryptography.Oid]::new('1.3.6.1.5.5.7.3.3'))
    if (-not $chain.Build($cert)) { throw 'The certificate does not pass Windows code-signing trust checks.' }
} finally { $chain.Dispose() }

$signTool = (Get-Item -LiteralPath $SignToolPath).FullName
$iscc = (Get-Item -LiteralPath $InnoCompilerPath).FullName
$destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$names = @('Deskmate.exe', 'Deskmate-Setup.exe', 'SHA256SUMS.txt')
foreach ($name in $names) {
    if (Test-Path -LiteralPath (Join-Path $destination $name)) { throw "Refusing to overwrite $name in $destination." }
}

function Invoke-Checked([string]$Executable, [string[]]$Arguments) {
    & $Executable @Arguments | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "$Executable exited with code $LASTEXITCODE." }
}

$stage = Join-Path $PSScriptRoot ('obj\signed-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage | Out-Null
$app = Join-Path $stage 'Deskmate.exe'
$setup = Join-Path $stage 'Deskmate-Setup.exe'
$timestamp = $TimestampUrl.AbsoluteUri
Invoke-Checked (Join-Path $PSScriptRoot 'build.cmd') @($app)
Invoke-Checked $signTool @('sign','/s','My','/sha1',$CertificateThumbprint,'/fd','SHA256','/tr',$timestamp,'/td','SHA256',$app)
$spec = '$q' + $signTool.Replace('$','$$') + '$q sign /s My /sha1 ' + $CertificateThumbprint +
    ' /fd SHA256 /tr $q' + $timestamp.Replace('$','$$') + '$q /td SHA256 $f'
Invoke-Checked $iscc @('/Q', "/O$stage", "/DSourceExe=$app", '/DSignedRelease=1', "/Sdeskmate=$spec", (Join-Path $PSScriptRoot 'installer\Deskmate.iss'))

foreach ($file in @($app, $setup)) {
    Invoke-Checked $signTool @('verify','/pa','/tw',$file)
    $signature = Get-AuthenticodeSignature -LiteralPath $file
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Thumbprint -ne $CertificateThumbprint -or
        -not $signature.TimeStamperCertificate) { throw "Invalid publisher signature or missing timestamp: $file" }
}
Get-FileHash -LiteralPath $app,$setup -Algorithm SHA256 |
    ForEach-Object { '{0}  {1}' -f $_.Hash.ToLowerInvariant(), [IO.Path]::GetFileName($_.Path) } |
    Set-Content -LiteralPath (Join-Path $stage 'SHA256SUMS.txt') -Encoding ascii
New-Item -ItemType Directory -Path $destination -Force | Out-Null
foreach ($name in $names) {
    [IO.File]::Copy((Join-Path $stage $name),(Join-Path $destination $name),$false)
}
Write-Output "Verified signed release: $destination"
