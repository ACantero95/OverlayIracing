type TelemetryPayload = {
  rpm?: number;
  gear?: number;
  speedKph?: number;
  throttle?: number;
  brake?: number;
  clutch?: number;
  steeringDeg?: number;
  tcActive?: boolean;
  absActive?: boolean;
};

type MapPayload = {
  full: boolean;
  playerCarIdx: number;
  cars: [number, number][];
};

type ListsPayload = {
  full: boolean;
  playerCarIdx?: number;
  standing: [number, number, number, number, number, number, number, string, number, string, number, string, boolean][];
  relative: [number, number, number, number, number, number, string, number, string, number, string, boolean][];
};

type SessionPayload = {
  trackKey?: string;
  sessionType?: string;
  estimatedLaps?: number;
  sof?: number;
  trackLengthMeters?: number;
};

type OverlayUpdate = {
  type: "overlay_update";
  ts: number;
  source?: "mock" | "live";
  telemetry?: TelemetryPayload;
  map?: MapPayload;
  lists?: ListsPayload;
  session?: SessionPayload;
};

type TrackLayout = {
  name: string;
  points: [number, number][];
};

type TrackPoint = {
  x: number;
  y: number;
  cumulative: number;
};

type WidgetPos = {
  x: number;
  y: number;
};

type TireStyle = {
  label: string;
  color: string;
};

type BrandSprite = {
  key: string;
  x: number;
  y: number;
  width: number;
  height: number;
  aliases: string[];
};

type UiOptions = {
  font: string;
  scale: number;
  opacity: number;
  compact: boolean;
  showTelemetry: boolean;
  showMap: boolean;
  showRelativeWidget: boolean;
  showStandingWidget: boolean;
  showTires: boolean;
  showIncidents: boolean;
  showLapProgress: boolean;
  showPositionChange: boolean;
  columnLayout: "balanced" | "driver-first" | "data-first";
  showRelativeGapTime: boolean;
  showRelativeGapMeters: boolean;
  showSessionMeta: boolean;
  showSof: boolean;
  showEstimatedLaps: boolean;
  showFlags: boolean;
};

type ViewMode = "overlay" | "settings";

const standingListEl = document.getElementById("standingList") as HTMLUListElement;
const relativeListEl = document.getElementById("relativeList") as HTMLUListElement;
const standingMetaEl = document.getElementById("standingMeta") as HTMLDivElement;
const relativeMetaEl = document.getElementById("relativeMeta") as HTMLDivElement;
const fontEl = document.getElementById("optFont") as HTMLSelectElement;
const scaleEl = document.getElementById("optScale") as HTMLInputElement;
const opacityEl = document.getElementById("optOpacity") as HTMLInputElement;
const compactEl = document.getElementById("optCompact") as HTMLInputElement;
const showTelemetryEl = document.getElementById("optShowTelemetry") as HTMLInputElement;
const showMapWidgetEl = document.getElementById("optShowMap") as HTMLInputElement;
const showRelativeWidgetEl = document.getElementById("optShowRelativeWidget") as HTMLInputElement;
const showStandingWidgetEl = document.getElementById("optShowStandingWidget") as HTMLInputElement;
const showTiresEl = document.getElementById("optShowTires") as HTMLInputElement;
const showIncEl = document.getElementById("optShowInc") as HTMLInputElement;
const showLapEl = document.getElementById("optShowLap") as HTMLInputElement;
const showPosChangeEl = document.getElementById("optShowPosChange") as HTMLInputElement;
const columnLayoutEl = document.getElementById("optColumnLayout") as HTMLSelectElement;
const showGapTimeEl = document.getElementById("optShowGapTime") as HTMLInputElement;
const showGapMetersEl = document.getElementById("optShowGapMeters") as HTMLInputElement;
const showSessionMetaEl = document.getElementById("optShowSessionMeta") as HTMLInputElement;
const showSofEl = document.getElementById("optShowSof") as HTMLInputElement;
const showEstLapsEl = document.getElementById("optShowEstLaps") as HTMLInputElement;
const showFlagsEl = document.getElementById("optShowFlags") as HTMLInputElement;
const resetLayoutEl = document.getElementById("optReset") as HTMLButtonElement;
const modeLiveEl = document.getElementById("optModeLive") as HTMLButtonElement;
const modeMockEl = document.getElementById("optModeMock") as HTMLButtonElement;
const interactionModeEl = document.getElementById("interactionMode") as HTMLDivElement;
const modeStatusEl = document.getElementById("modeStatus") as HTMLDivElement;
const wheelImgEl = document.getElementById("wheelImg") as HTMLImageElement;
const wheelFallbackEl = document.getElementById("wheelFallback") as HTMLDivElement;
const inputGraphEl = document.getElementById("inputGraph") as HTMLCanvasElement;
const inputGraphCtx = inputGraphEl.getContext("2d", { alpha: true }) as CanvasRenderingContext2D;
const telemetryBarThrottleEl = document.getElementById("telemetryBarThrottle") as HTMLSpanElement;
const telemetryBarBrakeEl = document.getElementById("telemetryBarBrake") as HTMLSpanElement;
const telemetryBarClutchEl = document.getElementById("telemetryBarClutch") as HTMLSpanElement;
const telemetryGearEl = document.getElementById("telemetryGear") as HTMLDivElement;
const telemetrySpeedEl = document.getElementById("telemetrySpeed") as HTMLSpanElement;
const telemetryRpmEl = document.getElementById("telemetryRpm") as HTMLSpanElement;
const telemetryReadoutEl = document.getElementById("telemetryReadout") as HTMLDivElement;

const canvas = document.getElementById("trackMap") as HTMLCanvasElement;
const ctx = canvas.getContext("2d", { alpha: true }) as CanvasRenderingContext2D;

const WS_URL = "ws://127.0.0.1:32123/ws/";
const CONTROL_URL = "http://127.0.0.1:32123/ws/mode";
const WIDGET_STORAGE_KEY = "overlay.widget.positions.v1";
const OPTIONS_STORAGE_KEY = "overlay.ui.options.v1";
const INPUT_HISTORY = 160;
const BRAND_LOGO_BASE_PATH = "./assets/brands";
const BRAND_SPRITE_URL = "./assets/icons/colored-car-icons-sprite.png";
const MOVE_ICON_UP_URL = "./assets/icons/up.svg";
const MOVE_ICON_DOWN_URL = "./assets/icons/down.svg";
const BRAND_SPRITE_TEXTURE_SIZE = 1024;
const BRAND_LOGO_MAX_WIDTH = 72;
const BRAND_LOGO_MAX_HEIGHT = 24;
const BRAND_LOGO_MAX_SCALE = 0.3;
const BRAND_SPRITES: BrandSprite[] = [
  { key: "audi", x: 129, y: 40, width: 126, height: 47, aliases: ["audi", "audisport"] },
  { key: "bmw", x: 264, y: 8, width: 112, height: 112, aliases: ["bmw", "bmwm", "bmwmotorsport"] },
  { key: "mercedes", x: 392, y: 8, width: 112, height: 112, aliases: ["mercedes", "mercedesbenz", "mercedesamg", "amg"] },
  { key: "ford", x: 513, y: 40, width: 126, height: 48, aliases: ["ford", "fordperformance"] },
  { key: "chevrolet", x: 641, y: 40, width: 126, height: 47, aliases: ["chevrolet", "chevy", "chevroletcorvette", "corvette", "c8r"] },
  { key: "ferrari", x: 796, y: 8, width: 71, height: 112, aliases: ["ferrari", "ferrarigt3"] },
  { key: "lamborghini", x: 910, y: 8, width: 100, height: 112, aliases: ["lamborghini", "lambo", "huracan"] },
  { key: "mclaren", x: 5, y: 157, width: 122, height: 69, aliases: ["mclaren", "mclarenautomotive"] },
  { key: "porsche", x: 148, y: 136, width: 87, height: 112, aliases: ["porsche", "porschemotorsport"] },
  { key: "dallara", x: 269, y: 136, width: 102, height: 112, aliases: ["dallara"] },
  { key: "astonmartin", x: 385, y: 177, width: 126, height: 29, aliases: ["astonmartin", "aston", "astonmartinracing"] },
  { key: "volkswagen", x: 523, y: 138, width: 107, height: 107, aliases: ["volkswagen", "vw", "vwgolf"] },
  { key: "honda", x: 641, y: 141, width: 125, height: 102, aliases: ["honda", "hondaracing", "hondaperformance"] },
  { key: "toyota", x: 897, y: 151, width: 126, height: 81, aliases: ["toyota", "toyotagazooracing"] },
  { key: "pontiac", x: 37, y: 264, width: 54, height: 112, aliases: ["pontiac"] },
  { key: "mazda", x: 132, y: 271, width: 120, height: 96, aliases: ["mazda"] },
  { key: "renault", x: 405, y: 264, width: 86, height: 112, aliases: ["renault", "renaultsport"] },
  { key: "subaru", x: 513, y: 289, width: 126, height: 62, aliases: ["subaru", "subarumotorsports"] },
  { key: "holden", x: 649, y: 265, width: 110, height: 110, aliases: ["holden"] },
  { key: "lotus", x: 776, y: 264, width: 112, height: 112, aliases: ["lotus", "lotuscars"] },
  { key: "cadillac", x: 898, y: 276, width: 124, height: 88, aliases: ["cadillac", "cadillacracing"] },
  { key: "kia", x: 1, y: 433, width: 126, height: 31, aliases: ["kia"] },
  { key: "lexus", x: 129, y: 402, width: 126, height: 92, aliases: ["lexus"] },
  { key: "nissan", x: 257, y: 395, width: 126, height: 106, aliases: ["nissan", "nismo"] },
  { key: "radical", x: 923, y: 392, width: 73, height: 112, aliases: ["radical", "radicalsportscars"] },
  { key: "hyundai", x: 131, y: 544, width: 122, height: 64, aliases: ["hyundai", "hyundain"] },
  { key: "acura", x: 389, y: 520, width: 118, height: 112, aliases: ["acura"] },
  { key: "buick", x: 520, y: 520, width: 112, height: 112, aliases: ["buick"] }
];

const cars = new Map<number, number>();
const standingRows: [number, number, number, number, number, number, number, string, number, string, number, string, boolean][] = [];
const relativeRows: [number, number, number, number, number, number, string, number, string, number, string, boolean][] = [];
const standingItemCache = new Map<number, HTMLLIElement>();
const relativeItemCache = new Map<number, HTMLLIElement>();
const baselinePositionByCar = new Map<number, number>();
const currentPositionByCar = new Map<number, number>();
const previousPositionByCar = new Map<number, number>();

const defaultWidgetPositions: Record<string, WidgetPos> = {
  telemetry: { x: 30, y: 30 },
  map: { x: 30, y: 150 },
  relative: { x: 490, y: 30 },
  standing: { x: 490, y: 390 },
  settings: { x: 790, y: 30 }
};

const defaultOptions: UiOptions = {
  font: "Segoe UI, Arial, sans-serif",
  scale: 1,
  opacity: 0.86,
  compact: false,
  showTelemetry: true,
  showMap: true,
  showRelativeWidget: true,
  showStandingWidget: true,
  showTires: true,
  showIncidents: true,
  showLapProgress: true,
  showPositionChange: true,
  columnLayout: "balanced",
  showRelativeGapTime: true,
  showRelativeGapMeters: false,
  showSessionMeta: true,
  showSof: true,
  showEstimatedLaps: true,
  showFlags: true
};

let playerCarIdx = -1;
let needsRender = true;
let trackPoints: TrackPoint[] = [];
let totalTrackLength = 0;
let currentTrackKey = "";
let lastRequestedLayout = "";
let uiOptions: UiOptions = defaultOptions;
let currentSource: "mock" | "live" | "--" = "--";
let currentSessionType = "--";
let currentEstimatedLaps = -1;
let currentSof = -1;
let currentTrackLengthMeters = 5000;
let currentInteractionMode: "passthrough" | "edit" = "passthrough";
const currentView: ViewMode = (() => {
  const params = new URLSearchParams(window.location.search);
  return params.get("view") === "settings" ? "settings" : "overlay";
})();

document.body.classList.add(currentView === "settings" ? "view-settings" : "view-overlay");

const throttleHistory = new Float32Array(INPUT_HISTORY);
const brakeHistory = new Float32Array(INPUT_HISTORY);
const clutchHistory = new Float32Array(INPUT_HISTORY);
const tcActiveHistory = new Uint8Array(INPUT_HISTORY);
const absActiveHistory = new Uint8Array(INPUT_HISTORY);
const tireBadgeCache = new Map<string, string>();
const flagIconCache = new Map<string, string>();
const missingFlagCodes = new Set<string>();
const brandSpriteMap = new Map<string, BrandSprite>();
const tireHistoryByCar = new Map<number, number[]>();
let historyWriteIndex = 0;
let historyFilled = false;
let lastRpm = 0;
let lastGear = 0;
let lastSpeedKph = 0;
let lastThrottle = 0;
let lastBrake = 0;
let lastClutch = 0;
let lastSteeringDeg = 0;
let lastTcActive = false;
let lastAbsActive = false;

for (const sprite of BRAND_SPRITES) {
  for (const alias of sprite.aliases) {
    brandSpriteMap.set(alias, sprite);
  }
}

function connect(): void {
  const socket = new WebSocket(WS_URL);

  socket.onopen = () => {
    modeStatusEl.textContent = currentSource === "--" ? "Fuente: conectando…" : `Fuente: ${currentSource.toUpperCase()}`;
  };

  socket.onclose = () => {
    modeStatusEl.textContent = "Fuente: reconectando…";
    window.setTimeout(connect, 1200);
  };

  socket.onerror = () => {
    modeStatusEl.textContent = "Fuente: error websocket";
  };

  socket.onmessage = (event) => {
    const data = JSON.parse(event.data) as OverlayUpdate;
    if (data.type !== "overlay_update") {
      return;
    }

    if (data.source) {
      currentSource = data.source;
      modeStatusEl.textContent = `Fuente: ${currentSource.toUpperCase()}`;
    }

    if (data.telemetry) {
      applyTelemetry(data.telemetry);
    }

    if (data.map) {
      applyMap(data.map);
    }

    if (data.lists) {
      applyLists(data.lists);
    }

    if (data.session) {
      applySession(data.session);
    }
  };
}

function applyTelemetry(payload: TelemetryPayload): void {
  if (payload.rpm !== undefined) {
    lastRpm = Math.max(0, payload.rpm);
  }

  if (payload.gear !== undefined) {
    lastGear = payload.gear;
  }

  if (payload.speedKph !== undefined) {
    lastSpeedKph = Math.max(0, payload.speedKph);
  }

  if (payload.throttle !== undefined) {
    lastThrottle = clamp01(payload.throttle);
  }

  if (payload.brake !== undefined) {
    lastBrake = clamp01(payload.brake);
  }

  if (payload.clutch !== undefined) {
    lastClutch = 1 - clamp01(payload.clutch);
  }

  if (payload.steeringDeg !== undefined) {
    lastSteeringDeg = -payload.steeringDeg;
    wheelImgEl.style.transform = `rotate(${lastSteeringDeg}deg)`;
  }

  if (payload.tcActive !== undefined) {
    lastTcActive = payload.tcActive;
  }

  if (payload.absActive !== undefined) {
    lastAbsActive = payload.absActive;
  }

  updateTelemetryHud();
  pushInputSample();
}

function applyMap(payload: MapPayload): void {
  if (payload.full) {
    cars.clear();
  }

  playerCarIdx = payload.playerCarIdx;

  for (let i = 0; i < payload.cars.length; i++) {
    const [carIdx, lapPct] = payload.cars[i];

    if (lapPct < 0) {
      cars.delete(carIdx);
      continue;
    }

    cars.set(carIdx, lapPct);
  }

  needsRender = true;
}

function applyLists(payload: ListsPayload): void {
  if (payload.playerCarIdx !== undefined && payload.playerCarIdx >= 0) {
    playerCarIdx = payload.playerCarIdx;
  }

  if (payload.full) {
    baselinePositionByCar.clear();
    currentPositionByCar.clear();
    previousPositionByCar.clear();
  }

  standingRows.length = 0;
  relativeRows.length = 0;

  for (let i = 0; i < payload.standing.length; i++) {
    standingRows.push(payload.standing[i]);
  }

  for (let i = 0; i < payload.relative.length; i++) {
    relativeRows.push(payload.relative[i]);
  }

  renderStanding();
  renderRelative();
}

function applySession(payload: SessionPayload): void {
  const trackKey = payload.trackKey ?? "";
  if (trackKey && trackKey !== currentTrackKey) {
    currentTrackKey = trackKey;
    tireHistoryByCar.clear();
    baselinePositionByCar.clear();
    currentPositionByCar.clear();
    void tryLoadTrackLayout(trackKey, false);
  }

  if (payload.sessionType !== undefined && payload.sessionType.trim().length > 0) {
    currentSessionType = payload.sessionType.trim().toUpperCase();
  }

  if (payload.estimatedLaps !== undefined) {
    currentEstimatedLaps = payload.estimatedLaps;
  }

  if (payload.sof !== undefined) {
    currentSof = payload.sof;
  }

  if (payload.trackLengthMeters !== undefined && payload.trackLengthMeters > 1000) {
    currentTrackLengthMeters = payload.trackLengthMeters;
  }

  renderListMeta();
}

function renderStanding(): void {
  renderListMeta();
  const visibleCars = new Set<number>();
  const groupedRows = new Map<number, [number, number, number, number, number, number, number, string, number, string, number, string, boolean][]>();
  const classOrder: number[] = [];

  for (let i = 0; i < standingRows.length; i++) {
    const row = standingRows[i];
    const classId = row[8];
    const key = classId >= 0 ? classId : -1;
    let rows = groupedRows.get(key);
    if (!rows) {
      rows = [];
      groupedRows.set(key, rows);
      classOrder.push(key);
    }

    rows.push(row);
  }

  const validClassCount = classOrder.filter((classId) => classId >= 0).length;
  const useClassSections = validClassCount > 1;
  const fragment = document.createDocumentFragment();

  for (let groupIndex = 0; groupIndex < classOrder.length; groupIndex++) {
    const classId = classOrder[groupIndex];
    const rows = groupedRows.get(classId) ?? [];

    if (useClassSections) {
      const header = document.createElement("li");
      header.className = "class-header-row";
      const classLabel = classId >= 0 ? `Clase ${groupIndex + 1}` : "General";
      header.innerHTML = `<span>${classLabel}</span><span>${rows.length} coches</span>`;
      fragment.appendChild(header);
    }

    for (let i = 0; i < rows.length; i++) {
      const [carIdx, position, classPosition, lapCompleted, lapPct, tireCompound, incidents, countryCode, , driverName, irating, carBrand, isInPit] = rows[i];
      const item = getOrCreateRowItem(standingItemCache, carIdx);
      visibleCars.add(carIdx);
      currentPositionByCar.set(carIdx, position);
      const previousPosition = previousPositionByCar.get(carIdx) ?? position;
      const stepChange = previousPosition - position;
      if (!baselinePositionByCar.has(carIdx)) {
        baselinePositionByCar.set(carIdx, position);
      }

      if (carIdx === playerCarIdx) {
        item.classList.add("player");
      } else {
        item.classList.remove("player");
      }
      item.classList.toggle("in-pit", !!isInPit);
      item.classList.add("data-row");
      item.classList.add("standing-row");
      item.classList.remove("relative-row");

      const lapText = uiOptions.showLapProgress ? `<span class="gap-badge gap-time">L${lapCompleted} ${(lapPct * 100).toFixed(1)}%</span>` : "";
      setCellText(item, 0, `P${position}`);
      setCellHtml(item, 1, uiOptions.showPositionChange ? buildPositionChangeHtml(carIdx, position, stepChange) : "");
      setFlagCell(item, 2, countryCode);
      setCellText(item, 3, normalizeDriverName(carIdx, driverName));
      setCellText(item, 4, `#${carIdx}`);
      setCellText(item, 5, formatIRating(irating));
      setBrandCell(item, 6, carBrand);
      setCellHtml(item, 7, lapText);
      setCellHtml(item, 8, uiOptions.showTires ? formatTire(carIdx, tireCompound) : "");
      setCellText(item, 9, uiOptions.showIncidents ? formatIncidents(incidents) : "");

      fragment.appendChild(item);
      previousPositionByCar.set(carIdx, position);
    }
  }

  standingListEl.replaceChildren(fragment);
  pruneListRows(standingListEl, standingItemCache, visibleCars);
  prunePositionMaps(visibleCars);
}

function renderRelative(): void {
  renderListMeta();
  const visibleCars = new Set<number>();

  for (let i = 0; i < relativeRows.length; i++) {
    const [carIdx, position, classPosition, deltaLaps, tireCompound, incidents, countryCode, , driverName, irating, carBrand, isInPit] = relativeRows[i];
    const item = getOrCreateRowItem(relativeItemCache, carIdx);
    visibleCars.add(carIdx);

    if (carIdx === playerCarIdx) {
      item.classList.add("player");
    } else {
      item.classList.remove("player");
    }
    item.classList.toggle("in-pit", !!isInPit);
    item.classList.add("data-row");
    item.classList.add("relative-row");
    item.classList.remove("standing-row");

    currentPositionByCar.set(carIdx, position);
    const previousPosition = previousPositionByCar.get(carIdx) ?? position;
    const stepChange = previousPosition - position;
    if (!baselinePositionByCar.has(carIdx)) {
      baselinePositionByCar.set(carIdx, position);
    }

    const relativeGapHtml = buildRelativeGapHtml(deltaLaps);
    setCellText(item, 0, `P${position}`);
    setCellHtml(item, 1, uiOptions.showPositionChange ? buildPositionChangeHtml(carIdx, position, stepChange) : "");
    setFlagCell(item, 2, countryCode);
    setCellText(item, 3, normalizeDriverName(carIdx, driverName));
    setCellText(item, 4, `#${carIdx}`);
    setCellText(item, 5, formatIRating(irating));
    setBrandCell(item, 6, carBrand);
    setCellHtml(item, 7, relativeGapHtml);
    setCellHtml(item, 8, uiOptions.showTires ? formatTire(carIdx, tireCompound) : "");
    setCellText(item, 9, uiOptions.showIncidents ? formatIncidents(incidents) : "");

    if (relativeListEl.children[i] !== item) {
      relativeListEl.appendChild(item);
    }

    previousPositionByCar.set(carIdx, position);
  }

  pruneListRows(relativeListEl, relativeItemCache, visibleCars);
}

function getOrCreateRowItem(cache: Map<number, HTMLLIElement>, carIdx: number): HTMLLIElement {
  let item = cache.get(carIdx);
  if (item) {
    return item;
  }

  item = document.createElement("li");
  item.dataset.carIdx = carIdx.toString();

  const pos = document.createElement("span");
  pos.className = "pos-cell";
  const move = document.createElement("span");
  move.className = "move-cell";
  const flag = document.createElement("span");
  flag.className = "flag-cell";
  const name = document.createElement("span");
  name.className = "name-cell";
  const number = document.createElement("span");
  number.className = "number-cell";
  const irating = document.createElement("span");
  irating.className = "irating-cell";
  const brand = document.createElement("span");
  brand.className = "brand-cell";
  const gap = document.createElement("span");
  gap.className = "gap-cell";
  const tire = document.createElement("span");
  tire.className = "dim tire-cell";
  const inc = document.createElement("span");
  inc.className = "dim inc-cell";

  item.append(pos, move, flag, name, number, irating, brand, gap, tire, inc);
  cache.set(carIdx, item);
  return item;
}

function setFlagCell(item: HTMLLIElement, index: number, countryCode: string): void {
  const cell = item.children[index] as HTMLElement | undefined;
  if (!cell) {
    return;
  }

  updateFlagSlot(cell, countryCode);
}

function prunePositionMaps(visibleCars: Set<number>): void {
  for (const key of baselinePositionByCar.keys()) {
    if (!visibleCars.has(key)) {
      baselinePositionByCar.delete(key);
    }
  }

  for (const key of currentPositionByCar.keys()) {
    if (!visibleCars.has(key)) {
      currentPositionByCar.delete(key);
    }
  }

  for (const key of previousPositionByCar.keys()) {
    if (!visibleCars.has(key)) {
      previousPositionByCar.delete(key);
    }
  }
}

function pruneListRows(
  listEl: HTMLUListElement,
  cache: Map<number, HTMLLIElement>,
  visibleCars: Set<number>
): void {
  for (const [carIdx, rowEl] of cache) {
    if (visibleCars.has(carIdx)) {
      continue;
    }

    cache.delete(carIdx);
    rowEl.remove();
  }

  if (listEl.children.length > visibleCars.size) {
    for (let i = listEl.children.length - 1; i >= 0; i--) {
      const child = listEl.children[i] as HTMLLIElement;
      const carIdx = Number(child.dataset.carIdx);
      if (!visibleCars.has(carIdx)) {
        child.remove();
      }
    }
  }
}

function updateTelemetryHud(): void {
  telemetryGearEl.textContent = formatGear(Math.round(lastGear));
  telemetrySpeedEl.textContent = Math.round(lastSpeedKph).toString();
  telemetryRpmEl.textContent = Math.round(lastRpm).toString();

  telemetryBarThrottleEl.style.height = `${Math.round(lastThrottle * 100)}%`;
  telemetryBarBrakeEl.style.height = `${Math.round(lastBrake * 100)}%`;
  telemetryBarClutchEl.style.height = `${Math.round(lastClutch * 100)}%`;

  telemetryBarThrottleEl.classList.toggle("warning", lastTcActive);
  telemetryBarBrakeEl.classList.toggle("warning", lastAbsActive);

  const rpmRatio = clamp01(lastRpm / 9000);
  telemetryReadoutEl.style.setProperty("--rpm-progress", rpmRatio.toFixed(3));
}

function setCellText(item: HTMLLIElement, index: number, text: string): void {
  const el = item.children[index] as HTMLElement | undefined;
  if (!el) {
    return;
  }

  if (el.textContent !== text) {
    el.textContent = text;
  }
}

function setCellHtml(item: HTMLLIElement, index: number, html: string): void {
  const el = item.children[index] as HTMLElement | undefined;
  if (!el) {
    return;
  }

  if (el.innerHTML !== html) {
    el.innerHTML = html;
  }
}

function buildRelativeGapHtml(deltaLaps: number): string {
  const badges: string[] = [];

  if (uiOptions.showRelativeGapTime) {
    badges.push(`<span class="gap-badge gap-time">${formatRelativeGapTime(deltaLaps)}</span>`);
  }

  if (uiOptions.showRelativeGapMeters) {
    badges.push(`<span class="gap-badge gap-meters">${formatRelativeGapMeters(deltaLaps)}</span>`);
  }

  if (badges.length === 0) {
    return "";
  }

  return `<span class="gap-group">${badges.join("")}</span>`;
}

function buildPositionChangeHtml(carIdx: number, currentPosition: number, stepChange: number): string {
  const baseline = baselinePositionByCar.get(carIdx) ?? currentPosition;
  const diff = baseline - currentPosition;
  const animationClass = stepChange > 0
    ? " move-animate-up"
    : stepChange < 0
      ? " move-animate-down"
      : "";

  if (diff > 0) {
    return `<span class="move-pill move-up${animationClass}"><span class="move-icon" style="--move-icon-url:url('${MOVE_ICON_UP_URL}')"></span><span>${diff}</span></span>`;
  }

  if (diff < 0) {
    return `<span class="move-pill move-down${animationClass}"><span class="move-icon" style="--move-icon-url:url('${MOVE_ICON_DOWN_URL}')"></span><span>${Math.abs(diff)}</span></span>`;
  }

  return `<span class="move-pill move-flat${animationClass}">•0</span>`;
}

function normalizeDriverName(carIdx: number, value: string): string {
  const trimmed = (value ?? "").trim();
  if (!trimmed || trimmed === "--") {
    return `Driver ${carIdx.toString().padStart(2, "0")}`;
  }

  return trimmed;
}

function normalizeCarBrand(value: string): string {
  const trimmed = (value ?? "").trim();
  return trimmed && trimmed !== "--" ? trimmed : "--";
}

function normalizeBrandAlias(value: string): string {
  return value
    .normalize("NFD")
    .replace(/[\u0300-\u036f]/g, "")
    .toLowerCase()
    .replace(/&/g, "and")
    .replace(/[^a-z0-9]/g, "");
}

function resolveBrandSprite(brandLabel: string): BrandSprite | null {
  const normalized = normalizeBrandAlias(brandLabel);
  if (!normalized) {
    return null;
  }

  const direct = brandSpriteMap.get(normalized);
  if (direct) {
    return direct;
  }

  for (const [alias, sprite] of brandSpriteMap) {
    if (normalized.includes(alias)) {
      return sprite;
    }
  }

  return null;
}

function getBrandLogoUrl(brandKey: string): string {
  return `${BRAND_LOGO_BASE_PATH}/${brandKey}.svg`;
}

function setBrandCell(item: HTMLLIElement, index: number, carBrand: string): void {
  const cell = item.children[index] as HTMLElement | undefined;
  if (!cell) {
    return;
  }

  const label = normalizeCarBrand(carBrand);
  const sprite = resolveBrandSprite(label);
  if (!sprite || label === "--") {
    if (cell.dataset.brandMode !== "text" || cell.textContent !== label) {
      cell.replaceChildren();
      cell.textContent = label;
      cell.dataset.brandMode = "text";
      cell.removeAttribute("title");
    }
    return;
  }

  const logoUrl = getBrandLogoUrl(sprite.key);
  if (cell.dataset.brandMode === "svg" && cell.dataset.brandKey === sprite.key) {
    return;
  }

  const logo = document.createElement("img");
  logo.className = "brand-logo-img";
  logo.src = logoUrl;
  logo.alt = label;
  logo.decoding = "sync";
  logo.loading = "eager";
  logo.addEventListener("error", () => {
    cell.replaceChildren();
    cell.textContent = label;
    cell.dataset.brandMode = "text";
    cell.removeAttribute("title");
  });

  cell.replaceChildren(logo);
  cell.dataset.brandMode = "svg";
  cell.dataset.brandKey = sprite.key;
  cell.title = label;
}

function formatIRating(value: number): string {
  if (value <= 0) {
    return "--";
  }

  if (value >= 1000) {
    return `${(value / 1000).toFixed(1)}k`;
  }

  return value.toString();
}

function updateFlagSlot(slot: HTMLElement, countryCode: string): void {
  if (!uiOptions.showFlags) {
    if (slot.childNodes.length > 0 || slot.textContent) {
      slot.replaceChildren();
      slot.textContent = "";
    }
    return;
  }

  const normalized = normalizeCountryCode(countryCode);
  if (!normalized) {
    if (slot.childNodes.length > 0 || slot.textContent) {
      slot.replaceChildren();
      slot.textContent = "";
    }
    return;
  }

  const flagUrl = getFlagIconUrl(normalized);
  if (!flagUrl) {
    slot.replaceChildren();
    slot.textContent = "🏁";
    return;
  }

  if (slot.textContent === "🏁") {
    slot.textContent = "";
  }

  let img = slot.querySelector<HTMLImageElement>("img.flag-icon");
  if (!img) {
    img = document.createElement("img");
    img.className = "flag-icon";
    img.decoding = "sync";
    img.loading = "eager";
    img.addEventListener("error", () => {
      const code = img?.dataset.code;
      if (code) {
        missingFlagCodes.add(code);
        flagIconCache.delete(code);
      }

      slot.replaceChildren();
      slot.textContent = "🏁";
    });
    slot.replaceChildren(img);
  }

  if (img.dataset.code !== normalized) {
    img.dataset.code = normalized;
  }

  if (img.dataset.url !== flagUrl) {
    img.dataset.url = flagUrl;
    img.src = flagUrl;
  }

  if (img.alt !== normalized) {
    img.alt = normalized;
  }
}

function renderListMeta(): void {
  if (!uiOptions.showSessionMeta) {
    standingMetaEl.textContent = "";
    relativeMetaEl.textContent = "";
    return;
  }

  const parts = [formatSessionType(currentSessionType)];
  if (uiOptions.showEstimatedLaps) {
    parts.push(currentEstimatedLaps > 0 ? `Laps est: ${currentEstimatedLaps}` : "Laps est: --");
  }

  if (uiOptions.showSof) {
    parts.push(currentSof > 0 ? `SOF: ${currentSof}` : "SOF: --");
  }

  const text = parts.join(" · ");
  standingMetaEl.textContent = text;
  relativeMetaEl.textContent = text;
}

function formatRelativeGapMeters(deltaLaps: number): string {
  const trackMeters = currentTrackLengthMeters > 1000 ? currentTrackLengthMeters : 5000;
  const gapMeters = deltaLaps * trackMeters;

  if (Math.abs(gapMeters) < 0.5) {
    return "0m";
  }

  return `${Math.round(gapMeters)}m`;
}

function formatRelativeGapTime(deltaLaps: number): string {
  const trackMeters = currentTrackLengthMeters > 1000 ? currentTrackLengthMeters : 5000;
  const speedMps = Math.max(40, lastSpeedKph / 3.6);
  const gapSeconds = (deltaLaps * trackMeters) / speedMps;

  if (Math.abs(gapSeconds) < 0.005) {
    return "0.00s";
  }

  return `${gapSeconds.toFixed(2)}s`;
}

function renderLoop(): void {
  if (needsRender) {
    renderMap();
    needsRender = false;
  }

  renderInputGraph();

  window.requestAnimationFrame(renderLoop);
}

function pushInputSample(): void {
  throttleHistory[historyWriteIndex] = lastThrottle;
  brakeHistory[historyWriteIndex] = lastBrake;
  clutchHistory[historyWriteIndex] = lastClutch;
  tcActiveHistory[historyWriteIndex] = lastTcActive ? 1 : 0;
  absActiveHistory[historyWriteIndex] = lastAbsActive ? 1 : 0;

  historyWriteIndex++;
  if (historyWriteIndex >= INPUT_HISTORY) {
    historyWriteIndex = 0;
    historyFilled = true;
  }
}

function renderInputGraph(): void {
  const w = inputGraphEl.width;
  const h = inputGraphEl.height;
  const count = historyFilled ? INPUT_HISTORY : historyWriteIndex;

  inputGraphCtx.clearRect(0, 0, w, h);
  inputGraphCtx.fillStyle = "rgba(2, 6, 23, 0.75)";
  inputGraphCtx.fillRect(0, 0, w, h);

  drawHistoryLineByState(inputGraphCtx, throttleHistory, tcActiveHistory, count, "#22c55e", "#ef4444");
  drawHistoryLineByState(inputGraphCtx, brakeHistory, absActiveHistory, count, "#ef4444", "#f59e0b");
  drawHistoryLine(inputGraphCtx, clutchHistory, count, "#eab308");

  inputGraphCtx.fillStyle = "rgba(226, 232, 240, 0.9)";
  inputGraphCtx.font = "10px Segoe UI, Arial";
  inputGraphCtx.fillText("THR", 6, 12);
  inputGraphCtx.fillText("BRK", 38, 12);
  inputGraphCtx.fillText("CLT", 70, 12);
}

function drawHistoryLine(
  context: CanvasRenderingContext2D,
  values: Float32Array,
  count: number,
  color: string
): void {
  if (count <= 1) {
    return;
  }

  context.strokeStyle = color;
  context.lineWidth = 1.6;
  context.beginPath();

  const width = inputGraphEl.width;
  const height = inputGraphEl.height;
  const start = historyFilled ? historyWriteIndex : 0;

  for (let i = 0; i < count; i++) {
    const idx = (start + i) % INPUT_HISTORY;
    const v = values[idx];
    const x = (i / (count - 1)) * (width - 1);
    const y = height - v * (height * 0.92) - 2;

    if (i === 0) {
      context.moveTo(x, y);
    } else {
      context.lineTo(x, y);
    }
  }

  context.stroke();
}

function drawHistoryLineByState(
  context: CanvasRenderingContext2D,
  values: Float32Array,
  states: Uint8Array,
  count: number,
  normalColor: string,
  activeColor: string
): void {
  if (count <= 1) {
    return;
  }

  context.lineWidth = 1.6;

  const width = inputGraphEl.width;
  const height = inputGraphEl.height;
  const start = historyFilled ? historyWriteIndex : 0;

  const getPoint = (sampleIndex: number): { x: number; y: number; active: boolean } => {
    const idx = (start + sampleIndex) % INPUT_HISTORY;
    const v = values[idx];
    const x = (sampleIndex / (count - 1)) * (width - 1);
    const y = height - v * (height * 0.92) - 2;
    return { x, y, active: states[idx] === 1 };
  };

  let previous = getPoint(0);
  for (let i = 1; i < count; i++) {
    const current = getPoint(i);
    context.strokeStyle = current.active ? activeColor : normalColor;
    context.beginPath();
    context.moveTo(previous.x, previous.y);
    context.lineTo(current.x, current.y);
    context.stroke();
    previous = current;
  }
}

function renderMap(): void {
  const w = canvas.width;
  const h = canvas.height;

  ctx.clearRect(0, 0, w, h);

  drawTrack();

  cars.forEach((lapPct, carIdx) => {
    const point = projectLapPct(lapPct);
    const isPlayer = carIdx === playerCarIdx;

    ctx.fillStyle = isPlayer ? "#22d3ee" : "#f8fafc";
    ctx.beginPath();
    ctx.arc(point.x, point.y, isPlayer ? 6 : 4, 0, Math.PI * 2);
    ctx.fill();
  });
}

function drawTrack(): void {
  if (trackPoints.length < 2) {
    buildFallbackCircle();
  }

  ctx.strokeStyle = "rgba(148, 163, 184, 0.55)";
  ctx.lineWidth = 16;
  ctx.beginPath();
  ctx.moveTo(trackPoints[0].x, trackPoints[0].y);
  for (let i = 1; i < trackPoints.length; i++) {
    ctx.lineTo(trackPoints[i].x, trackPoints[i].y);
  }
  ctx.closePath();
  ctx.stroke();

  ctx.strokeStyle = "rgba(2, 6, 23, 0.9)";
  ctx.lineWidth = 8;
  ctx.beginPath();
  ctx.moveTo(trackPoints[0].x, trackPoints[0].y);
  for (let i = 1; i < trackPoints.length; i++) {
    ctx.lineTo(trackPoints[i].x, trackPoints[i].y);
  }
  ctx.closePath();
  ctx.stroke();
}

function buildFallbackCircle(): void {
  const count = 180;
  const cx = canvas.width * 0.5;
  const cy = canvas.height * 0.5;
  const radius = Math.min(canvas.width, canvas.height) * 0.39;

  trackPoints = [];
  totalTrackLength = 0;

  for (let i = 0; i < count; i++) {
    const angle = (i / count) * Math.PI * 2 - Math.PI / 2;
    const x = cx + Math.cos(angle) * radius;
    const y = cy + Math.sin(angle) * radius;

    if (i > 0) {
      totalTrackLength += distance(trackPoints[i - 1].x, trackPoints[i - 1].y, x, y);
    }

    trackPoints.push({ x, y, cumulative: totalTrackLength });
  }

  totalTrackLength += distance(trackPoints[count - 1].x, trackPoints[count - 1].y, trackPoints[0].x, trackPoints[0].y);
}

function buildTrackFromLayout(layout: TrackLayout): void {
  if (layout.points.length < 4) {
    buildFallbackCircle();
    return;
  }

  const paddedW = canvas.width - 36;
  const paddedH = canvas.height - 36;

  let minX = Number.POSITIVE_INFINITY;
  let maxX = Number.NEGATIVE_INFINITY;
  let minY = Number.POSITIVE_INFINITY;
  let maxY = Number.NEGATIVE_INFINITY;

  for (let i = 0; i < layout.points.length; i++) {
    const [x, y] = layout.points[i];
    if (x < minX) minX = x;
    if (x > maxX) maxX = x;
    if (y < minY) minY = y;
    if (y > maxY) maxY = y;
  }

  const spanX = Math.max(0.0001, maxX - minX);
  const spanY = Math.max(0.0001, maxY - minY);
  const scale = Math.min(paddedW / spanX, paddedH / spanY);

  const offsetX = (canvas.width - spanX * scale) * 0.5;
  const offsetY = (canvas.height - spanY * scale) * 0.5;

  trackPoints = [];
  totalTrackLength = 0;

  for (let i = 0; i < layout.points.length; i++) {
    const [rawX, rawY] = layout.points[i];
    const x = offsetX + (rawX - minX) * scale;
    const y = offsetY + (rawY - minY) * scale;

    if (i > 0) {
      totalTrackLength += distance(trackPoints[i - 1].x, trackPoints[i - 1].y, x, y);
    }

    trackPoints.push({ x, y, cumulative: totalTrackLength });
  }

  totalTrackLength += distance(trackPoints[trackPoints.length - 1].x, trackPoints[trackPoints.length - 1].y, trackPoints[0].x, trackPoints[0].y);
  modeStatusEl.textContent = `Fuente: ${currentSource.toUpperCase()} · layout: ${layout.name}`;
}

function projectLapPct(lapPct: number): { x: number; y: number } {
  if (trackPoints.length < 2 || totalTrackLength <= 0) {
    return { x: canvas.width * 0.5, y: canvas.height * 0.5 };
  }

  const pct = normalizePct(lapPct);
  const target = pct * totalTrackLength;

  for (let i = 1; i < trackPoints.length; i++) {
    const prev = trackPoints[i - 1];
    const curr = trackPoints[i];

    if (target <= curr.cumulative) {
      const segmentStart = prev.cumulative;
      const segmentLength = Math.max(0.0001, curr.cumulative - segmentStart);
      const t = (target - segmentStart) / segmentLength;

      return {
        x: prev.x + (curr.x - prev.x) * t,
        y: prev.y + (curr.y - prev.y) * t
      };
    }
  }

  return { x: trackPoints[0].x, y: trackPoints[0].y };
}

function normalizePct(value: number): number {
  if (value >= 0 && value <= 1) {
    return value;
  }

  const floored = Math.floor(value);
  return value - floored;
}

function distance(ax: number, ay: number, bx: number, by: number): number {
  const dx = bx - ax;
  const dy = by - ay;
  return Math.sqrt(dx * dx + dy * dy);
}

function clamp01(value: number): number {
  if (value < 0) {
    return 0;
  }

  if (value > 1) {
    return 1;
  }

  return value;
}

function formatGear(value: number): string {
  if (value < 0) {
    return "R";
  }

  if (value === 0) {
    return "N";
  }

  return value.toString();
}

function formatDeltaLaps(deltaLaps: number): string {
  if (Math.abs(deltaLaps) < 0.0001) {
    return "±0.000L";
  }

  const sign = deltaLaps > 0 ? "+" : "";
  return `${sign}${deltaLaps.toFixed(3)}L`;
}

function setupDraggableWidgets(): void {
  if (currentView !== "overlay") {
    return;
  }

  const widgets = document.querySelectorAll<HTMLElement>(".widget");
  const saved = loadWidgetPositions();
  const interactiveSelector = "button, input, select, textarea, a";

  widgets.forEach((widget) => {
    const widgetId = widget.dataset.widget;
    if (!widgetId) {
      return;
    }

    const position = saved[widgetId] ?? defaultWidgetPositions[widgetId] ?? { x: 20, y: 20 };
    widget.style.left = `${position.x}px`;
    widget.style.top = `${position.y}px`;

    widget.addEventListener("pointerdown", (event) => {
      if (event.button !== 0) {
        return;
      }

      const target = event.target as HTMLElement | null;
      if (target?.closest(interactiveSelector) && !event.shiftKey) {
        return;
      }

      event.preventDefault();

      const startX = event.clientX;
      const startY = event.clientY;
      const initialLeft = widget.offsetLeft;
      const initialTop = widget.offsetTop;

      widget.classList.add("dragging");
      widget.setPointerCapture(event.pointerId);

      const onMove = (moveEvent: PointerEvent): void => {
        const nextX = initialLeft + (moveEvent.clientX - startX);
        const nextY = initialTop + (moveEvent.clientY - startY);

        widget.style.left = `${Math.max(0, nextX)}px`;
        widget.style.top = `${Math.max(0, nextY)}px`;
      };

      const onUp = (): void => {
        widget.classList.remove("dragging");
        widget.removeEventListener("pointermove", onMove);
        widget.removeEventListener("pointerup", onUp);
        saveWidgetPosition(widgetId, { x: widget.offsetLeft, y: widget.offsetTop });
      };

      widget.addEventListener("pointermove", onMove);
      widget.addEventListener("pointerup", onUp, { once: true });
    });
  });
}

function loadWidgetPositions(): Record<string, WidgetPos> {
  const raw = window.localStorage.getItem(WIDGET_STORAGE_KEY);
  if (!raw) {
    return {};
  }

  try {
    return JSON.parse(raw) as Record<string, WidgetPos>;
  } catch {
    return {};
  }
}

function saveWidgetPosition(widgetId: string, position: WidgetPos): void {
  const current = loadWidgetPositions();
  current[widgetId] = position;
  window.localStorage.setItem(WIDGET_STORAGE_KEY, JSON.stringify(current));
}

async function tryLoadTrackLayoutFromQuery(): Promise<void> {
  const params = new URLSearchParams(window.location.search);
  const layoutName = params.get("layout");

  if (!layoutName) {
    await tryLoadTrackLayout("sample-road", true);
    return;
  }

  await tryLoadTrackLayout(layoutName, true);
}

async function tryLoadTrackLayout(layoutNameOrKey: string, fromQuery: boolean): Promise<void> {
  const layoutName = sanitizeLayoutName(layoutNameOrKey);
  if (!layoutName) {
    if (fromQuery) {
      buildFallbackCircle();
    }
    return;
  }

  if (layoutName === lastRequestedLayout) {
    return;
  }

  lastRequestedLayout = layoutName;

  try {
    const response = await fetch(`./track-layouts/${layoutName}.json`);
    if (!response.ok) {
      if (!fromQuery && layoutName !== "sample-road") {
        await tryLoadTrackLayout("sample-road", true);
      }
      return;
    }

    const layout = (await response.json()) as TrackLayout;
    buildTrackFromLayout(layout);
  } catch {
    if (!fromQuery && layoutName !== "sample-road") {
      await tryLoadTrackLayout("sample-road", true);
      return;
    }

    buildFallbackCircle();
    modeStatusEl.textContent = `Fuente: ${currentSource.toUpperCase()} · fallback circular`;
  }
}

function sanitizeLayoutName(input: string): string {
  const cleaned = input.trim().toLowerCase().replace(/[^a-z0-9-_]/g, "-").replace(/-+/g, "-").replace(/^-|-$/g, "");
  return cleaned;
}

function setupOptions(): void {
  uiOptions = loadUiOptions();

  fontEl.value = uiOptions.font;
  scaleEl.value = Math.round(uiOptions.scale * 100).toString();
  opacityEl.value = Math.round(uiOptions.opacity * 100).toString();
  compactEl.checked = uiOptions.compact;
  showTelemetryEl.checked = uiOptions.showTelemetry;
  showMapWidgetEl.checked = uiOptions.showMap;
  showRelativeWidgetEl.checked = uiOptions.showRelativeWidget;
  showStandingWidgetEl.checked = uiOptions.showStandingWidget;
  showTiresEl.checked = uiOptions.showTires;
  showIncEl.checked = uiOptions.showIncidents;
  showLapEl.checked = uiOptions.showLapProgress;
  showPosChangeEl.checked = uiOptions.showPositionChange;
  columnLayoutEl.value = uiOptions.columnLayout;
  showGapTimeEl.checked = uiOptions.showRelativeGapTime;
  showGapMetersEl.checked = uiOptions.showRelativeGapMeters;
  showSessionMetaEl.checked = uiOptions.showSessionMeta;
  showSofEl.checked = uiOptions.showSof;
  showEstLapsEl.checked = uiOptions.showEstimatedLaps;
  showFlagsEl.checked = uiOptions.showFlags;

  const onChange = (): void => {
    uiOptions = {
      font: fontEl.value,
      scale: Number(scaleEl.value) / 100,
      opacity: Number(opacityEl.value) / 100,
      compact: compactEl.checked,
      showTelemetry: showTelemetryEl.checked,
      showMap: showMapWidgetEl.checked,
      showRelativeWidget: showRelativeWidgetEl.checked,
      showStandingWidget: showStandingWidgetEl.checked,
      showTires: showTiresEl.checked,
      showIncidents: showIncEl.checked,
      showLapProgress: showLapEl.checked,
      showPositionChange: showPosChangeEl.checked,
      columnLayout: (columnLayoutEl.value as UiOptions["columnLayout"]) ?? "balanced",
      showRelativeGapTime: showGapTimeEl.checked,
      showRelativeGapMeters: showGapMetersEl.checked,
      showSessionMeta: showSessionMetaEl.checked,
      showSof: showSofEl.checked,
      showEstimatedLaps: showEstLapsEl.checked,
      showFlags: showFlagsEl.checked
    };

    applyUiOptions();
    saveUiOptions(uiOptions);
    renderStanding();
    renderRelative();
  };

  fontEl.addEventListener("change", onChange);
  scaleEl.addEventListener("input", onChange);
  opacityEl.addEventListener("input", onChange);
  compactEl.addEventListener("change", onChange);
  showTelemetryEl.addEventListener("change", onChange);
  showMapWidgetEl.addEventListener("change", onChange);
  showRelativeWidgetEl.addEventListener("change", onChange);
  showStandingWidgetEl.addEventListener("change", onChange);
  showTiresEl.addEventListener("change", onChange);
  showIncEl.addEventListener("change", onChange);
  showLapEl.addEventListener("change", onChange);
  showPosChangeEl.addEventListener("change", onChange);
  columnLayoutEl.addEventListener("change", onChange);
  showGapTimeEl.addEventListener("change", onChange);
  showGapMetersEl.addEventListener("change", onChange);
  showSessionMetaEl.addEventListener("change", onChange);
  showSofEl.addEventListener("change", onChange);
  showEstLapsEl.addEventListener("change", onChange);
  showFlagsEl.addEventListener("change", onChange);
  modeMockEl.addEventListener("click", () => {
    void requestDataMode("mock");
  });
  modeLiveEl.addEventListener("click", () => {
    void requestDataMode("live");
  });

  resetLayoutEl.addEventListener("click", () => {
    window.localStorage.removeItem(WIDGET_STORAGE_KEY);
    location.reload();
  });

  applyUiOptions();

  window.addEventListener("storage", (event) => {
    if (event.key === OPTIONS_STORAGE_KEY) {
      uiOptions = loadUiOptions();
      applyUiOptions();
      renderStanding();
      renderRelative();
    }

    if (event.key === WIDGET_STORAGE_KEY && currentView === "overlay") {
      location.reload();
    }
  });
}

async function requestDataMode(mode: "mock" | "live"): Promise<void> {
  try {
    const response = await fetch(CONTROL_URL, {
      method: "POST",
      headers: {
        "Content-Type": "application/json"
      },
      body: JSON.stringify({ mode })
    });

    if (!response.ok) {
      modeStatusEl.textContent = "Fuente: error al cambiar modo";
      return;
    }

    const payload = (await response.json()) as { mode?: string };
    currentSource = payload.mode === "mock" ? "mock" : "live";
    modeStatusEl.textContent = `Fuente: ${currentSource.toUpperCase()}`;
  } catch {
    modeStatusEl.textContent = "Fuente: backend no disponible";
  }
}

async function refreshDataMode(): Promise<void> {
  try {
    const response = await fetch(CONTROL_URL);
    if (!response.ok) {
      return;
    }

    const payload = (await response.json()) as { mode?: string };
    if (payload.mode === "mock" || payload.mode === "live") {
      currentSource = payload.mode;
      modeStatusEl.textContent = `Fuente: ${currentSource.toUpperCase()}`;
    }
  } catch {
    // Ignorar; se actualizará por websocket cuando conecte.
  }
}

function setupWheelImage(): void {
  wheelImgEl.addEventListener("error", () => {
    wheelImgEl.src = "./assets/wheel-placeholder.svg";
    wheelFallbackEl.style.display = "flex";
  });

  wheelImgEl.addEventListener("load", () => {
    wheelFallbackEl.style.display = "none";
  });
}

function setupInteractionModeListener(): void {
  const renderInteractionMode = (): void => {
    const text = currentInteractionMode === "passthrough"
      ? "Interacción: PASSTHROUGH (Ctrl+Shift+L)"
      : "Interacción: EDICIÓN (Ctrl+Shift+L)";
    interactionModeEl.textContent = text;
  };

  window.addEventListener("overlay-interaction-mode", (event: Event) => {
    const custom = event as CustomEvent<{ mode?: string }>;
    if (custom.detail?.mode === "edit") {
      currentInteractionMode = "edit";
    } else if (custom.detail?.mode === "passthrough") {
      currentInteractionMode = "passthrough";
    }

    renderInteractionMode();
  });

  renderInteractionMode();
}

function applyUiOptions(): void {
  document.documentElement.style.setProperty("--overlay-font", uiOptions.font);
  document.documentElement.style.setProperty("--overlay-scale", uiOptions.scale.toString());
  document.documentElement.style.setProperty("--overlay-opacity", uiOptions.opacity.toString());
  document.documentElement.style.setProperty("--row-padding-y", uiOptions.compact ? "2px" : "4px");
  document.body.dataset.columnLayout = uiOptions.columnLayout;

  setWidgetVisibility("telemetry", uiOptions.showTelemetry);
  setWidgetVisibility("map", uiOptions.showMap);
  setWidgetVisibility("relative", uiOptions.showRelativeWidget);
  setWidgetVisibility("standing", uiOptions.showStandingWidget);
  setWidgetVisibility("settings", currentView === "settings");

  renderListMeta();
}

function setWidgetVisibility(widgetId: string, visible: boolean): void {
  const widget = document.querySelector<HTMLElement>(`.widget[data-widget="${widgetId}"]`);
  if (!widget) {
    return;
  }

  widget.style.display = visible ? "" : "none";
}

function loadUiOptions(): UiOptions {
  const raw = window.localStorage.getItem(OPTIONS_STORAGE_KEY);
  if (!raw) {
    return { ...defaultOptions };
  }

  try {
    const parsed = JSON.parse(raw) as Partial<UiOptions>;
    const scale = typeof parsed.scale === "number" ? Math.min(1.4, Math.max(0.8, parsed.scale)) : defaultOptions.scale;
    const opacity = typeof parsed.opacity === "number" ? Math.min(1, Math.max(0.45, parsed.opacity)) : defaultOptions.opacity;

    return {
      ...defaultOptions,
      ...parsed,
      scale,
      opacity
    };
  } catch {
    return { ...defaultOptions };
  }
}

function saveUiOptions(options: UiOptions): void {
  window.localStorage.setItem(OPTIONS_STORAGE_KEY, JSON.stringify(options));
}

function formatTire(carIdx: number, value: number): string {
  registerTireCompound(carIdx, value);

  const compounds = tireHistoryByCar.get(carIdx) ?? [];
  if (compounds.length === 0) {
    return "--";
  }

  const recentCompounds = compounds.slice(-4);
  const title = recentCompounds.map((compound) => getTireStyle(compound).label).join(" · ");
  const icons = recentCompounds
    .map((compound) => {
      const style = getTireStyle(compound);
      const badgeUrl = getTireBadgeUrl(style);
      return `<img src="${badgeUrl}" alt="${style.label}" />`;
    })
    .join("");

  return `<span class="tire-stack" title="${title}">${icons}</span>`;
}

function registerTireCompound(carIdx: number, value: number): void {
  if (value < 0) {
    return;
  }

  const history = tireHistoryByCar.get(carIdx);
  if (!history) {
    tireHistoryByCar.set(carIdx, [value]);
    return;
  }

  if (history.includes(value)) {
    return;
  }

  history.push(value);
}

function getTireStyle(value: number): TireStyle {
  switch (value) {
    case 0:
      return { label: "SOFT", color: "#EE252A" };
    case 1:
      return { label: "MED", color: "#F2D329" };
    case 2:
      return { label: "HARD", color: "#FFFFFF" };
    case 3:
      return { label: "INT", color: "#39B54A" };
    case 4:
      return { label: "WET", color: "#00AEEF" };
    default:
      return value < 0
        ? { label: "--", color: "#94A3B8" }
        : { label: `T${value}`, color: "#94A3B8" };
  }
}

function getTireBadgeUrl(style: TireStyle): string {
  const cacheKey = style.color;
  const cached = tireBadgeCache.get(cacheKey);
  if (cached) {
    return cached;
  }

  const svg = `<svg viewBox="0 0 100 100" xmlns="http://www.w3.org/2000/svg" aria-hidden="true"><circle cx="50" cy="50" r="48" fill="#0F0F0F"/><circle cx="50" cy="50" r="39" fill="none" stroke="${style.color}" stroke-width="8"/><circle cx="50" cy="50" r="26" fill="#717171"/><circle cx="50" cy="50" r="20" fill="#5E5E5E"/><circle cx="50" cy="50" r="8" fill="#FFFFFF"/></svg>`;
  const url = `data:image/svg+xml;utf8,${encodeURIComponent(svg)}`;
  tireBadgeCache.set(cacheKey, url);
  return url;
}

function formatIncidents(value: number): string {
  if (value < 0) {
    return "x--";
  }

  return `x${value}`;
}

function formatSessionType(value: string): string {
  if (!value || value === "--") {
    return "Session: --";
  }

  return `Session: ${value}`;
}

function normalizeCountryCode(code: string): string {
  const normalized = (code ?? "").trim().toUpperCase();
  if (!/^[A-Z]{2}$/.test(normalized)) {
    return "";
  }

  return normalized;
}

function getFlagIconUrl(countryCode: string): string {
  const normalized = normalizeCountryCode(countryCode);
  if (!normalized) {
    return "";
  }

  if (missingFlagCodes.has(normalized)) {
    return "";
  }

  const cached = flagIconCache.get(normalized);
  if (cached) {
    return cached;
  }

  const url = `./assets/flags/${normalized.toLowerCase()}.webp`;
  flagIconCache.set(normalized, url);
  return url;
}

function formatFlag(countryCode: string): string {
  const code = normalizeCountryCode(countryCode);
  if (!code) {
    return "";
  }

  const flagUrl = getFlagIconUrl(code);
  return `<img class="flag-icon" src="${flagUrl}" alt="${code}" loading="lazy" decoding="async" onerror="this.onerror=null;this.replaceWith(document.createTextNode('🏁'))" />`;
}

setupDraggableWidgets();
setupOptions();
setupInteractionModeListener();
void refreshDataMode();

if (currentView === "overlay") {
  updateTelemetryHud();
  setupWheelImage();
  void tryLoadTrackLayoutFromQuery();
  connect();
  renderLoop();
}
