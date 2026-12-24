# Takes the README pictures from a hidden, isolated test window. The invented projects are on a temporary drive letter, so no
# real folder or user name is in the pictures. They land in docs\screenshots.
#   dotnet build app\Chilli.csproj -c Release -o out
#   powershell -NoProfile -File tests\readme-shots\shoot.ps1
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "..\..\scripts\window-test.ps1")
Assert-UserAway

$Drive = "P:"   # agent.js, shoot.js and the settings below name it
if (Test-Path "$Drive\") { throw "$Drive is already in use" }

$projects = New-ScratchFolder "readme"
$readme = @'
# Web shop

A small demo shop.

## Run it

```powershell
npm install
npm run dev
```

## Folders

| Folder | What is in it |
|---|---|
| `src` | pages and cart |
| `tests` | checkout tests |

- [x] Cart
- [x] Discount codes
- [ ] Order emails
'@
$checkout = @'
import { applyCode } from './codes.js';

export function total(items, code) {
  const sum = items.reduce((s, i) => s + i.price * i.qty, 0);
  return applyCode(sum, code);
}
'@
$codes = @'
const CODES = { WELCOME: 0.1 };
export const applyCode = (sum, code) => sum * (1 - (CODES[code] || 0));
'@
New-DemoFile $projects "web-shop\README.md" $readme
New-DemoFile $projects "web-shop\src\checkout.js" $checkout
New-DemoFile $projects "web-shop\src\codes.js" $codes
New-DemoFile $projects "web-shop\src\cart.js" "export const cart = [];"
New-DemoFile $projects "web-shop\tests\checkout.test.js" "// checkout tests"
New-DemoFile $projects "web-shop\docs\discounts.md" "# Discount codes"
New-DemoFile $projects "web-shop\package.json" '{ "name": "web-shop" }'
New-DemoFile $projects "api-server\src\routes\login.js" "// sign in"
New-DemoFile $projects "docs-site\install.md" "# Install"
New-DemoFile $projects "mobile-app\src\DatePicker.js" "// date picker"

$agent = (Join-Path $PSScriptRoot "agent.js").Replace("\", "/")
$test = New-WindowTest -Name pubshots -OwnTranscripts -Config @{
  theme = "warm"
  startDir = "$Drive\web-shop"
  help = @{ tourDone = $true }
  notify = @{ toast = $false }
  claude = @{ command = "node `"$agent`"" }
}
$pictures = Join-Path $RepoRoot "docs\screenshots"
New-Item -ItemType Directory -Force $pictures | Out-Null
& subst.exe $Drive $projects
if ($LASTEXITCODE) { throw "The drive letter $Drive could not be made" }
try {
  Start-TestWindow $test -Width 1456
  Invoke-WindowTest $test "readme-shots\shoot.js" @($pictures, (Join-Path $test.Data "go"))
} finally {
  Stop-TestWindow $test
  & subst.exe $Drive /D
}
Complete-WindowTest "README PICTURES"
