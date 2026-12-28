# --- Config ---
$RepoName    = "VictusUtilities"
$Visibility  = "public"   # change to "private" if you want it hidden first
$Description = "HP Victus system & hardware utilities (C#/.NET)"
$ZipPath     = Join-Path $PSScriptRoot "VictusUtilities.zip"
$TargetDir   = Join-Path $PSScriptRoot "VictusUtilities"

# --- Pre-checks ---
if (-not (Get-Command git -ErrorAction SilentlyContinue)) {
    Write-Error "git isn't installed or not in PATH."
    exit 1
}
if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
    Write-Error "GitHub CLI (gh) isn't installed. Grab it with: winget install GitHub.cli"
    exit 1
}

# Check gh login status
gh auth status 2>&1 | Out-Null
if ($LASTEXITCODE -ne 0) {
    Write-Host "Not logged in to GitHub CLI. Starting login..." -ForegroundColor Yellow
    gh auth login
}

# --- Unzip if needed ---
if (-not (Test-Path $TargetDir)) {
    if (-not (Test-Path $ZipPath)) {
        Write-Error "Couldn't find $ZipPath or $TargetDir. Put VictusUtilities.zip next to this script."
        exit 1
    }
    Write-Host "Extracting $ZipPath..." -ForegroundColor Cyan
    Expand-Archive -Path $ZipPath -DestinationPath $PSScriptRoot -Force
}

Set-Location $TargetDir

# --- Create .gitignore (same idea as VictusRgbStudio) ---
if (-not (Test-Path ".gitignore")) {
    @"
# Build outputs & binaries
*.exe
*.dll
*.pdb
*.zip
bin/
obj/
publish/

# Logs & local config
*.log
*.bak
*.tmp
config.json
settings.json
"@ | Set-Content -Path ".gitignore" -Encoding UTF8
    Write-Host "Created .gitignore" -ForegroundColor Green
}

# --- Init & Commit ---
if (-not (Test-Path ".git")) {
    git init -b main
}

git add .
git commit -m "Initial commit: VictusUtilities source, docs, and build script"

# --- Create GitHub repo & push ---
$visFlag = if ($Visibility -eq "private") { "--private" } else { "--public" }

gh repo create $RepoName $visFlag `
    --description $Description `
    --source=. `
    --remote=origin `
    --push

Write-Host "`nDone! Opening repo in browser..." -ForegroundColor Green
gh repo view --web