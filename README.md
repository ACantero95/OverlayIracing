# Overlay iRacing

Overlay en tiempo real para iRacing con:
- Telemetría (RPM, marcha, speed, inputs)
- Track map
- `Relative` (3 arriba + tú + 3 abajo)
- `Standing`
- Resaltado de pilotos en box

## Estado actual
- ✅ Backend + cliente conectados por WebSocket local.
- ✅ Soporte `mock/live` con cambio en caliente.
- ✅ Relative centrado en jugador (3 arriba + tú + 3 abajo).
- ✅ Formato de gaps con signo y resaltado de coches en box.
- ⚠️ En algunos equipos, Electron puede fallar por caché/GPU (workaround incluido abajo).

## Estructura
- `IracingOverlay.Backend/` → backend .NET (WebSocket + modo mock/live)
- `OverlayClient/` → cliente TypeScript + Electron

## Requisitos
- .NET SDK 8+
- Node.js 20+
- iRacing abierto (solo para modo `live`)

## Arranque rápido

### 1) Backend
Desde la raíz:

```powershell
dotnet build .\IracingOverlay.Backend\IracingOverlay.Backend.csproj -c Debug
dotnet run --project .\IracingOverlay.Backend\IracingOverlay.Backend.csproj -c Debug
```

Endpoints:
- WebSocket: `ws://127.0.0.1:32123/ws/`
- Control modo: `http://127.0.0.1:32123/ws/mode`

Cambiar modo en caliente:

```powershell
Invoke-RestMethod -Method Post -Uri http://127.0.0.1:32123/ws/mode -ContentType 'application/json' -Body '{"mode":"live"}'
```

Para mock, usa `{\"mode\":\"mock\"}`.

### 2) Frontend (cliente)

```powershell
Set-Location .\OverlayClient
npm install
npm run build
npm run overlay
```

## Flujo recomendado de uso
1. Arranca backend.
2. Pon modo `live` si estás en sesión real.
3. Arranca overlay.
4. Si no usas iRacing en ese momento, pon modo `mock`.

## Capturas
Puedes añadir screenshots en `docs/images/` y enlazarlos aquí:

- Relative + Standing
- Track map + Telemetría
- Ejemplo de coche en box resaltado

Ejemplo de enlace Markdown:

```md
![Relative](docs/images/relative.png)
```

## Roadmap

### Hecho
- [x] Pipeline base backend (.NET) + frontend (TS/Electron)
- [x] Modo `mock` para pruebas sin iRacing
- [x] Modo `live` con control HTTP
- [x] Relative con foco en jugador
- [x] Highlight visual de pilotos en box

### Siguiente
- [ ] Afinar equivalencia exacta con el relative oficial de iRacing en todas las sesiones
- [ ] Ajustar heurística de gaps en casos de baja velocidad (pit/safety car)
- [ ] Añadir snapshots de ejemplo en `docs/images`
- [ ] Crear release inicial (`v0.1.0`)

## Troubleshooting rápido

### El backend no arranca / `dotnet run` falla
Normalmente hay un proceso viejo bloqueando el binario o el puerto.

```powershell
Get-CimInstance Win32_Process | Where-Object { $_.Name -eq 'IracingOverlay.Backend.exe' -or $_.CommandLine -like '*IracingOverlay.Backend*' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
```

Luego vuelve a lanzar `dotnet run`.

### Electron/overlay falla por caché o GPU

```powershell
Set-Location .\OverlayClient
if (-not (Test-Path "..\.tmp\electron-user-data")) { New-Item -ItemType Directory -Path "..\.tmp\electron-user-data" | Out-Null }
$env:ELECTRON_DISABLE_GPU='1'
npx electron . --user-data-dir="..\.tmp\electron-user-data"
```

### Verificar si backend está vivo

```powershell
try { Invoke-RestMethod -Method Get -Uri http://127.0.0.1:32123/ws/mode | ConvertTo-Json -Compress } catch { "BACKEND_OFFLINE" }
```

## Git
Repositorio publicado en:
- https://github.com/ACantero95/OverlayIracing.git

## Licencia
Pendiente de definir.
