# Arranca o Triply em desenvolvimento: PostgreSQL (Docker), a API e a Web, cada uma na sua janela.
# Uso, na raiz do repositório:  .\scripts\dev.ps1
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

if (-not (Get-Command docker -ErrorAction SilentlyContinue)) {
    Write-Error "O Docker não está instalado. Instala o Docker Desktop (https://www.docker.com/products/docker-desktop/) e volta a correr este script."
}

Write-Host "A arrancar o PostgreSQL..." -ForegroundColor Cyan
docker compose up -d --wait postgres

Write-Host "A arrancar a API (http://localhost:5181) e a Web (http://localhost:5180)..." -ForegroundColor Cyan
Start-Process powershell -ArgumentList "-NoExit", "-Command", "dotnet run --project `"$root\src\Triply.Api`" --launch-profile http"
Start-Process powershell -ArgumentList "-NoExit", "-Command", "dotnet run --project `"$root\src\Triply.Web`" --launch-profile http"

Write-Host "Pronto. Abre http://localhost:5180 quando as duas janelas disserem 'Now listening'." -ForegroundColor Green
