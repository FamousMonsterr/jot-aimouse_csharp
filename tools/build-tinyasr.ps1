# Builds tinyasr.dll, the library of the default engine, from its pinned source -> third_party\tinyasr\tinyasr.dll
# (Rust: https://rustup.rs with the MSVC build tools). Does nothing when the library of this commit is there already.
# Usage: pwsh -NoProfile -File tools/build-tinyasr.ps1 [-Force]
param([switch]$Force)
$ErrorActionPreference = "Stop"
$commit = "82df8aaa266baacd80f54f80459028dd24e55b31"
$repository = "https://github.com/dkaraush/tinyasr"
$target = "x86_64-pc-windows-msvc"
$folder = Join-Path (Split-Path -Parent $PSScriptRoot) "third_party/tinyasr"
$library = Join-Path $folder "tinyasr.dll"
$stamp = Join-Path $folder "tinyasr.commit"
if (-not $Force -and (Test-Path $library) -and (Test-Path $stamp) -and (Get-Content $stamp -Raw).Trim() -eq $commit) {
  Write-Host "tinyasr.dll of $($commit.Substring(0, 8)) is there"
  return
}
if (-not (Get-Command cargo -ErrorAction SilentlyContinue)) { throw "Rust not found, tinyasr.dll cannot be built: winget install -e --id Rustlang.Rustup" }

function Invoke-Checked([string]$what, [scriptblock]$command) {
  & $command
  if ($LASTEXITCODE -ne 0) { throw "$what failed ($LASTEXITCODE)" }
}

$source = Join-Path ([IO.Path]::GetTempPath()) "tinyasr-$($commit.Substring(0, 12))"
if (Test-Path $source) { Remove-Item $source -Recurse -Force }
try {
  # Only the sources: the models of the repository weigh more than a gigabyte.
  Invoke-Checked "git init" { git init --quiet $source }
  Invoke-Checked "git remote" { git -C $source remote add origin $repository }
  Invoke-Checked "git sparse-checkout" { git -C $source sparse-checkout set --no-cone /src/ /include/ /Cargo.toml /LICENSE /README.md }
  Invoke-Checked "git fetch" { git -C $source fetch --quiet --depth 1 --filter=blob:none origin $commit }
  Invoke-Checked "git checkout" { git -C $source checkout --quiet FETCH_HEAD }
  $got = (git -C $source rev-parse HEAD).Trim()
  if ($got -ne $commit) { throw "the source is $got, not $commit" }
  Push-Location $source
  try {
    Invoke-Checked "cargo" { cargo rustc --release --target $target --features c-api --crate-type cdylib -- -C target-feature=+crt-static }
  } finally { Pop-Location }
  Copy-Item (Join-Path $source "target/$target/release/tinyasr.dll") $library -Force
  Set-Content $stamp $commit
} finally {
  if (Test-Path $source) { Remove-Item $source -Recurse -Force -ErrorAction SilentlyContinue }
}
Get-Item $library | Select-Object Name, @{n = "KB"; e = { [math]::Round($_.Length / 1KB) }}, LastWriteTime
