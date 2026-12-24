# The header of the viewer for each kind of file, wide and narrow, and closing its tabs.
#   powershell -NoProfile -File scripts\test-viewer-header.ps1 [-Shots <folder>]
param([string]$Shots = "")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

$env:FAKE_CLAUDE_BULK = "60"
$folder = Join-Path (New-ScratchFolder "viewer-header") "setlist-app"
New-DemoFile $folder "notes.txt" "Setlist export notes`r`n- tour dates from the CSV`r`n- keep encore last"
New-DemoFile $folder "README.md" "# Setlist app`r`n`r`nExports a tour **setlist** as CSV and PDF.`r`n`r`n| Song | Length |`r`n|---|---|`r`n| Opening | 3:40 |"
New-DemoFile $folder "tour-2026.csv" "date,city,venue`r`n2026-01-10,Chennai,Music Academy`r`n2026-01-12,Bengaluru,Phoenix Arena`r`n2026-01-15,Mumbai,NSCI Dome"
New-DemoFile $folder "deploy.ps1" "Write-Host 'deploying setlist app'"
Copy-Item (Join-Path $RepoRoot "assets\branding\app-icons\chilli-1024.png") (Join-Path $folder "cover.png")
$pdf = @"
%PDF-1.4
1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj
2 0 obj<</Type/Pages/Kids[3 0 R]/Count 1>>endobj
3 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 300 200]/Contents 4 0 R/Resources<</Font<</F1 5 0 R>>>>>>endobj
4 0 obj<</Length 44>>stream
BT /F1 18 Tf 30 100 Td (Tour setlist) Tj ET
endstream endobj
5 0 obj<</Type/Font/Subtype/Type1/BaseFont/Helvetica>>endobj
trailer<</Root 1 0 R>>
%%EOF
"@
[IO.File]::WriteAllText((Join-Path $folder "setlist.pdf"), $pdf, [Text.Encoding]::ASCII)
# "Café list" in Latin-1, and the first bytes of a Windows program.
[IO.File]::WriteAllBytes((Join-Path $folder "latin1.txt"), [byte[]](0x43, 0x61, 0x66, 0xE9, 0x20, 0x6C, 0x69, 0x73, 0x74))
[IO.File]::WriteAllBytes((Join-Path $folder "installer.exe"), [byte[]](0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00, 0x04, 0x00))
$test = New-WindowTest -Name viewerheader -FakeClaude "fake-claude.js" -OwnTranscripts -Shots $Shots
try {
  Start-TestWindow $test
  Invoke-WindowTest $test "test-viewer-header-ui.js" @("--fx", $folder)
} finally {
  Stop-TestWindow $test
}
Complete-WindowTest "VIEWER HEADER"
