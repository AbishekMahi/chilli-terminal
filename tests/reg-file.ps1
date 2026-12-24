# Reads or writes one value in the private registry file of a setup test, never in the real registry.
#   powershell -NoProfile -File tests\reg-file.ps1 -File <file> -Key <key> [-Name <value name>] [-Set <text>]
param(
  [Parameter(Mandatory = $true)][string]$File,
  [Parameter(Mandatory = $true)][string]$Key,
  [string]$Name = "",
  [string]$Set = ""
)
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

Add-Type -Namespace ChilliTest -Name Registry -MemberDefinition @'
[DllImport("advapi32", CharSet = CharSet.Unicode)]
public static extern int RegLoadAppKey(string file, out Microsoft.Win32.SafeHandles.SafeRegistryHandle key, int access, int options, int reserved);
'@
$AllAccess = 0xF003F
$handle = $null
$code = [ChilliTest.Registry]::RegLoadAppKey($File, [ref]$handle, $AllAccess, 0, 0)
if ($code) { throw "registry file: error $code" }

$root = [Microsoft.Win32.RegistryKey]::FromHandle($handle)
[Console]::OutputEncoding = [Text.Encoding]::UTF8
if ($Set) {
  $entry = $root.CreateSubKey($Key)
  $entry.SetValue($Name, $Set)
  $entry.Close()
} else {
  $entry = $root.OpenSubKey($Key)
  if ($entry) {
    [Console]::Write([string]$entry.GetValue($Name))
    $entry.Close()
  } else {
    [Console]::Write("(no key)")
  }
}
$root.Close()
