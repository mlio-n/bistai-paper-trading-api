@echo off
setlocal enabledelayedexpansion
cd /d "%~dp0"

set "API_URL=http://localhost:5245"
set "HEALTH_URL=%API_URL%/health/ready"
set "SWAGGER_URL=%API_URL%/swagger"

echo [1/4] Checking Docker daemon...
docker info >nul 2>&1
if errorlevel 1 (
    echo [ERROR] Docker is not running. Please start Docker Desktop, wait until it is ready, and re-run this script.
    pause
    exit /b 1
)

echo [2/4] Starting PostgreSQL container...
docker compose up -d postgres
if errorlevel 1 (
    echo [ERROR] Failed to start PostgreSQL with Docker Compose.
    pause
    exit /b 1
)

echo Waiting for PostgreSQL ^(bistai-paper-trading-db^) to become healthy...
set /a ATTEMPTS=0
:wait_pg
set "PG_STATUS="
for /f "delims=" %%i in ('docker inspect --format "{{.State.Health.Status}}" bistai-paper-trading-db 2^>nul') do set "PG_STATUS=%%i"
if /i "%PG_STATUS%"=="healthy" goto pg_ready
set /a ATTEMPTS+=1
if %ATTEMPTS% GEQ 30 (
    echo [ERROR] PostgreSQL did not become healthy within 60 seconds ^(last status: %PG_STATUS%^).
    pause
    exit /b 1
)
timeout /t 2 /nobreak >nul
goto wait_pg

:pg_ready
echo PostgreSQL is healthy.

echo [3/4] Checking and applying EF Core migrations...
dotnet ef --version >nul 2>&1
if errorlevel 1 (
    echo [INFO] dotnet-ef CLI not found. Enabling automatic migration on API startup.
    set "Database__AutoMigrate=true"
    goto start_api
)

dotnet ef database update -p src/BistaiPaperTrading.Infrastructure -s src/BistaiPaperTrading.Api
if errorlevel 1 (
    echo [ERROR] Failed to apply EF Core migrations.
    pause
    exit /b 1
)

:start_api
echo [4/4] Starting BISTAI Paper Trading API on %API_URL% ...
echo Swagger UI will open automatically at %SWAGGER_URL% once the API is ready.

start "" /b powershell -NoProfile -Command "for ($i=0; $i -lt 30; $i++) { Start-Sleep -Seconds 1; try { $r = Invoke-WebRequest -UseBasicParsing -Uri '%HEALTH_URL%' -TimeoutSec 2; if ($r.StatusCode -eq 200) { Start-Process '%SWAGGER_URL%'; break } } catch {} }"

dotnet run --project src/BistaiPaperTrading.Api --launch-profile http
if errorlevel 1 (
    echo [ERROR] API exited with an error.
    pause
    exit /b 1
)
