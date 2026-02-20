import { app, BrowserWindow, globalShortcut, screen } from "electron";

const OVERLAY_URL = process.env.OVERLAY_URL;

let overlayWindow;
let settingsWindow;
let clickThrough = true;

function getViewUrl(view) {
  if (OVERLAY_URL) {
    const url = new URL(OVERLAY_URL);
    url.searchParams.set("view", view);
    return url.toString();
  }

  return null;
}

function notifyInteractionMode() {
  const mode = clickThrough ? "passthrough" : "edit";
  const script = `window.dispatchEvent(new CustomEvent("overlay-interaction-mode", { detail: { mode: "${mode}" } }));`;
  [overlayWindow, settingsWindow].forEach((windowRef) => {
    if (!windowRef || windowRef.isDestroyed()) {
      return;
    }

    windowRef.webContents.executeJavaScript(script).catch(() => {
      // Ignorar si aún no está lista la página.
    });
  });
}

function applyClickThrough() {
  if (!overlayWindow || overlayWindow.isDestroyed()) {
    return;
  }

  overlayWindow.setIgnoreMouseEvents(clickThrough, { forward: true });
}

function getTargetDisplay() {
  const cursorPoint = screen.getCursorScreenPoint();
  return screen.getDisplayNearestPoint(cursorPoint);
}

function fitWindowToDisplay() {
  if (!overlayWindow || overlayWindow.isDestroyed()) {
    return;
  }

  const display = getTargetDisplay();
  overlayWindow.setBounds(display.bounds);
}

function createWindow() {
  const display = getTargetDisplay();

  overlayWindow = new BrowserWindow({
    x: display.bounds.x,
    y: display.bounds.y,
    width: display.bounds.width,
    height: display.bounds.height,
    frame: false,
    transparent: true,
    backgroundColor: "#00000000",
    alwaysOnTop: true,
    skipTaskbar: true,
    hasShadow: false,
    webPreferences: {
      contextIsolation: true,
      nodeIntegration: false
    }
  });

  overlayWindow.setAlwaysOnTop(true, "screen-saver");
  overlayWindow.setVisibleOnAllWorkspaces(true, { visibleOnFullScreen: true });
  overlayWindow.setFullScreenable(false);
  applyClickThrough();

  const overlayUrl = getViewUrl("overlay");
  if (overlayUrl) {
    overlayWindow.loadURL(overlayUrl);
  } else {
    overlayWindow.loadFile("index.html", { query: { view: "overlay" } });
  }

  overlayWindow.webContents.on("did-finish-load", () => {
    fitWindowToDisplay();
    notifyInteractionMode();
  });

  settingsWindow = new BrowserWindow({
    width: 360,
    height: 760,
    minWidth: 320,
    minHeight: 560,
    alwaysOnTop: true,
    backgroundColor: "#0b1120",
    title: "iRacing Overlay Settings",
    webPreferences: {
      contextIsolation: true,
      nodeIntegration: false
    }
  });

  const settingsUrl = getViewUrl("settings");
  if (settingsUrl) {
    settingsWindow.loadURL(settingsUrl);
  } else {
    settingsWindow.loadFile("index.html", { query: { view: "settings" } });
  }

  settingsWindow.webContents.on("did-finish-load", () => {
    notifyInteractionMode();
  });
}

app.whenReady().then(() => {
  createWindow();

  screen.on("display-metrics-changed", () => {
    fitWindowToDisplay();
  });

  screen.on("display-added", () => {
    fitWindowToDisplay();
  });

  screen.on("display-removed", () => {
    fitWindowToDisplay();
  });

  globalShortcut.register("CommandOrControl+Shift+L", () => {
    clickThrough = !clickThrough;
    applyClickThrough();
    notifyInteractionMode();
    const state = clickThrough ? "CLICK-THROUGH" : "EDIT MODE";
    console.log(`[Overlay] ${state}`);
  });

  globalShortcut.register("CommandOrControl+Shift+A", () => {
    if (!overlayWindow) {
      return;
    }

    const next = !overlayWindow.isAlwaysOnTop();
    overlayWindow.setAlwaysOnTop(next, "screen-saver");
  });

  globalShortcut.register("CommandOrControl+Shift+Q", () => {
    app.quit();
  });
});

app.on("will-quit", () => {
  globalShortcut.unregisterAll();
});

app.on("window-all-closed", () => {
  app.quit();
});
