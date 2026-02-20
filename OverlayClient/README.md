# Overlay Client (Mapa + Relative + Standing)

## Requisitos
- Node.js 20+

## Comandos
```bash
npm install
npm run build
npm run serve
```

Abrir:
- http://127.0.0.1:5173

El cliente se conecta a:
- ws://127.0.0.1:32123/ws/

## Siempre en primer plano (encima de iRacing)
Con el servidor web ya levantado (`npm run serve`):

```bash
npm run overlay
```

Atajos en la ventana overlay (Electron):
- `Ctrl + Shift + L`: alterna click-through (bloquear/desbloquear interacción del mouse)
- `Ctrl + Shift + A`: alterna always-on-top
- `Ctrl + Shift + Q`: cerrar overlay

## Widgets movibles
- Telemetry, Track Map, Relative y Standing se arrastran desde el header.
- Las posiciones se guardan en `localStorage`.

## Opciones visuales (widget Settings)
- Fuente (Segoe UI / Inter / Roboto / Orbitron)
- Escala global del overlay
- Opacidad global
- Filas compactas
- Toggles por columna en listas: tires, incidents, lap progress, delta
- Botones para cambiar fuente de datos en caliente: `Usar datos reales` / `Usar mock`

## Telemetría avanzada
- Gráfico en tiempo real para acelerador, freno, embrague y volante.
- Rotación de volante usando imagen en `assets/wheel.png`.

Si quieres usar tu volante personalizado, copia tu imagen como:
- `OverlayClient/assets/wheel.png`

Si no existe, se muestra fallback visual.

## Trazado real (layout)
Puedes cargar un layout real/propio por query string:

- http://127.0.0.1:5173/?layout=sample-road

Coloca tus layouts en `track-layouts/*.json` con formato:

```json
{
	"name": "mi-circuito",
	"points": [[0.1, 0.4], [0.2, 0.3], [0.4, 0.25]]
}
```

### Auto-layout por pista detectada
El backend envía `session.trackKey` y el cliente intentará cargar automáticamente:

- `track-layouts/<trackKey>.json`

Ejemplo: si `trackKey` es `road-atlanta`, buscará `track-layouts/road-atlanta.json`.

## Notas sobre datos premium en listas
- `Relative` y `Standing` ya soportan mostrar tires e incidents por coche.
- Si iRacing/SDK no expone esos arrays en esa sesión concreta, se verá `--` como fallback.

## Desarrollo
Para recompilar TypeScript en caliente:
```bash
npm run watch
```
