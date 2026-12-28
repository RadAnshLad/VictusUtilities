# --- Config ---
$RepoName    = "VictusUtilities"
$Visibility  = "public"
$Author      = "Shreyansh Pandey (RadAnshLad)"
$Year        = "2026"
$Description = "HP Victus system & hardware utilities (C#/.NET)"
$ZipPath     = Join-Path $PSScriptRoot "VictusUtilities.zip"
$TargetDir   = Join-Path $PSScriptRoot "VictusUtilities"

# --- Pre-checks ---
if (-not (Get-Command git -ErrorAction SilentlyContinue)) {
    Write-Error "git isn't installed or not in PATH. Run: winget install --id Git.Git -e --source winget (then restart PowerShell)."
    exit 1
}
if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
    Write-Error "GitHub CLI (gh) isn't installed. Run: winget install --id GitHub.cli -e --source winget (then restart PowerShell)."
    exit 1
}

# Check gh login
gh auth status 2>&1 | Out-Null
if ($LASTEXITCODE -ne 0) {
    Write-Host "Logging in to GitHub CLI..." -ForegroundColor Yellow
    gh auth login
}

# --- Unzip if needed ---
if (-not (Test-Path $TargetDir)) {
    if (-not (Test-Path $ZipPath)) {
        Write-Error "Couldn't find $ZipPath or $TargetDir."
        exit 1
    }
    Write-Host "Extracting $ZipPath..." -ForegroundColor Cyan
    Expand-Archive -Path $ZipPath -DestinationPath $PSScriptRoot -Force
}

Set-Location $TargetDir

# --- Add MIT LICENSE ---
if (-not (Test-Path "LICENSE")) {
    @"
MIT License

Copyright (c) $Year $Author

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
"@ | Set-Content -Path "LICENSE" -Encoding UTF8
    Write-Host "Created MIT LICENSE" -ForegroundColor Green
}

# --- Add .gitignore ---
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

# OS / IDE junk
.vs/
.vscode/
Thumbs.db
desktop.ini
"@ | Set-Content -Path ".gitignore" -Encoding UTF8
    Write-Host "Created .gitignore" -ForegroundColor Green
}

# --- Init & Commit ---
if (-not (Test-Path ".git")) {
    git init -b main
}

# Make sure git has a name/email set locally if not globally
if (-not (git config user.name)) {
    git config user.name "RadAnshLad"
}

git add .
git commit -m "Initial commit: VictusUtilities source, docs, build script, and MIT license"

# --- Create Public GitHub Repo & Push ---
$visFlag = if ($Visibility -eq "private") { "--private" } else { "--public" }

gh repo create $RepoName $visFlag `
    --description $Description `
    --source=. `
    --remote=origin `
    --push

Write-Host "`nDone! Opening repo in browser..." -ForegroundColor Green
gh repo view --web