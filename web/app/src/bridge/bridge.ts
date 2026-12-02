/**
 * Bridge between the web UI and the WPF host (WebView2 messages).
 * In a plain browser (dev), host calls are absent and the page falls back to
 * drag-drop + file input; the model is fetched as a Blob URL.
 */

export interface BridgeCheckResult {
  level: "Ok" | "Warning" | "Blocked";
  code: string;
  message: string;
  fixHint?: string;
}

export interface BridgeSettings {
  codeWalkerPath?: string;
  legacyPath?: string;
  enhancedPath?: string;
  saPath?: string;
  inputPath?: string;
  outputPath?: string;
  /** Liquid glass surfaces (D18): off, on, or auto (auto disables it below 60 fps). */
  glass?: "off" | "on" | "auto";
  theme?: "dark" | "light";
  /** Accent hue preset (11-ui-revamp-plan.md §11). */
  accent?: "indigo" | "violet" | "cyan" | "teal" | "amber" | "rose" | "mono";
  /** Interface density. */
  density?: "comfortable" | "compact";
  /** Motion: auto, reduced or off. */
  motion?: "auto" | "reduced" | "off";
  /** Frame-rate chip visibility. */
  showFps?: "off" | "auto" | "always";
  /** Device-pixel-ratio cap. */
  pixelRatioCap?: "auto" | "1" | "1.5" | "2";
  /** MSAA in the viewer. */
  msaa?: "on" | "off";
}

export interface BridgeOpenResult {
  ok: boolean;
  glbUrl?: string;
  fileName?: string;
  error?: string;
  /** Absolute path of the opened file (M8 flow: arms the Convert tab). */
  sourcePath?: string;
  checks?: BridgeCheckResult[];
  reportWarnings?: BridgeCheckResult[];
}
export interface BridgeConvertStep {
  label: string;
  detail?: string;
}

export interface BridgeDetectResult {
  ok: boolean;
  error?: string;
  /** sa | legacy | enhanced */
  format?: string;
  formatLabel?: string;
  vehicleName?: string;
  partCount?: number;
  textureCount?: number;
  boneCount?: number;
  templateProfile?: string;
}

export interface BridgeConvertResult {
  ok: boolean;
  error?: string;
  outputDir?: string;
  modelName?: string;
  packName?: string;
  dlcRpfPath?: string;
  yftPath?: string;
  ytdPath?: string;
  installTxtPath?: string;
  outputFiles?: string[];
  steps?: BridgeConvertStep[];
  warnings?: BridgeCheckResult[];
  errors?: BridgeCheckResult[];
  reportPath?: string;
  qualitySummary?: string;
  glbUrl?: string;
}

export interface BridgeConvertRequest {
  inputPath: string;
  /** enhanced-addon | enhanced-replace | legacy | preview */
  target: string;
  modelName?: string;
  outputDir?: string;
  profile?: string;
  /** M8 flow: add-on identity options (all optional, defaults derived). */
  gameName?: string;
  makeName?: string;
  vehicleClass?: string;
  /** "stock" (template handling) or "sa" (convert the SA entry). */
  handlingMode?: string;
  layout?: string;
  /** M8 tuning: "on" (default) converts/synthesizes mod parts; "off" skips them. */
  tuning?: string;
  /** M8 paint-as-livery: "on" (default) makes baked paint repaintable; "off" skips it. */
  liveries?: string;
}

export interface BridgeHandlingPreview {
  ok: boolean;
  error?: string;
  sourceVehicle?: string;
  mass?: number;
  numberOfGears?: number;
  maxVelocityKmh?: number;
  engineAcceleration?: number;
  driveType?: string;
  engineType?: string;
  brakeDeceleration?: number;
  steeringLock?: number;
  tractionMultiplier?: number;
}

/** Host-initiated progress events during a conversion (M8 L2). */
export interface ConvertProgressEvent {
  type: "convertProgress";
  step: BridgeConvertStep;
  done: number;
  total: number;
}

/** Host event: a source file's raw path (OS drop, or the Convert browse flow). */
export interface SourceDroppedEvent {
  type: "sourceDropped";
  path: string;
}

export function onSourceDropped(handler: (event: SourceDroppedEvent) => void): () => void {
  const listener = (ev: { data: unknown }) => {
    const data = ev.data as SourceDroppedEvent | undefined;
    if (data?.type === "sourceDropped") handler(data);
  };
  window.chrome?.webview?.addEventListener("message", listener);
  return () => window.chrome?.webview?.removeEventListener("message", listener);
}

export function onConvertProgress(handler: (event: ConvertProgressEvent) => void): () => void {
  const listener = (ev: { data: unknown }) => {
    const data = ev.data as ConvertProgressEvent | undefined;
    if (data?.type === "convertProgress") handler(data);
  };
  window.chrome?.webview?.addEventListener("message", listener);
  return () => window.chrome?.webview?.removeEventListener("message", listener);
}

export interface BridgeReadinessCheck {
  id: string;
  label: string;
  ok: boolean;
  detail?: string;
  fixHint?: string;
}

export interface BridgeLiveryPreview {
  ok: boolean;
  error?: string;
  originalUrl?: string;
  neutralizedUrl?: string;
  textureName?: string;
  /** True when the paint carries colour (the neutralization changes it). */
  hasBakedPaint?: boolean;
}

export interface BridgeTuningAnalysis {
  ok: boolean;
  error?: string;
  /** Slots found in the SA upgrade frames (real geometry). */
  harnessedSlots?: string[];
  /** Slots that would be synthesized (generic, fitted to the body). */
  synthesizedSlots?: string[];
  /** Recognized SA upgrade frame names. */
  harnessPartNames?: string[];
  /** True when the paint is baked into the diffuse (needs neutralizing). */
  hasBakedPaint?: boolean;
  paintMaterialCount?: number;
  canMakeLiveries?: boolean;
}

export interface Bridge {
  available: boolean;
  openFile(): Promise<BridgeOpenResult>;
  /** Open a file by absolute path (used when a file is dropped onto the app). */
  openPath(path: string): Promise<BridgeOpenResult>;
  /** Open a file that was dropped onto the page (sent as base64 when no path is available). */
  openDroppedFile(name: string, base64: string): Promise<BridgeOpenResult>;
  /** Hand a dropped File to the host so it can read the real path (WebView2 API). */
  sendDroppedFile(file: File): Promise<boolean>;
  getSettings(): Promise<BridgeSettings>;
  saveSettings(settings: BridgeSettings): Promise<BridgeSettings>;
  runDoctor(): Promise<BridgeCheckResult[]>;
  pickDirectory(): Promise<string | null>;
  detectDefaults(): Promise<BridgeSettings>;
  /** Open Explorer on a folder (or select a file) from the host. */
  revealInExplorer(path: string): Promise<boolean>;
  windowAction(action: "minimize" | "maximize" | "close"): Promise<boolean>;
  log(message: string): Promise<boolean>;
  /** M8: detect a source model's format and quick stats. */
  detectSource(path: string): Promise<BridgeDetectResult>;
  /** M8: run a conversion; progress arrives via onConvertProgress. */
  convert(request: BridgeConvertRequest): Promise<BridgeConvertResult>;
  /** M8: open Explorer on the conversion output folder. */
  openFolder(path: string): Promise<boolean>;
  /** M8: native file dialog that returns a .dff/.yft path without opening it. */
  pickFile(): Promise<string | null>;
  /** M8 L6: the generated-map thumbnails for a converted model. */
  getGeneratedMaps(modelPath: string): Promise<BridgeGeneratedMap[]>;
  /** M8 L2: the INSTALL.txt content for the result card (null when absent). */
  getInstallGuide(installTxtPath: string): Promise<string | null>;
  /** M8 flow: pre-conversion checkup (source, textures, template, output). */
  checkReadiness(path: string, target?: string): Promise<BridgeReadinessCheck[]>;
  /** M8 flow: stage a converted model into the viewer (returns a glb URL). */
  stageGlb(path: string): Promise<BridgeOpenResult>;
  /** M8 flow: the SA handling entry preview (performance stats). */
  getHandlingPreview(vehicleName: string): Promise<BridgeHandlingPreview>;
  /** M8 L7: what tuning can be done for a source (harnessed vs synthesized slots). */
  analyzeTuning(sourcePath: string): Promise<BridgeTuningAnalysis>;
  /** M8 L7: the before/after preview of the paint-as-livery neutralization. */
  getLiveryPreview(sourcePath: string): Promise<BridgeLiveryPreview>;
  /** M8 flow: generate damage variants on the fly (stages a new glb). */
  generateDamage(sourcePath: string, severity?: string): Promise<BridgeGenerateDamageResult>;
}

export interface BridgeGenerateDamageResult {
  ok: boolean;
  error?: string;
  glbUrl?: string;
  damagedPartCount?: number;
  warnings?: BridgeCheckResult[];
}

export interface BridgeGeneratedMap {
  name: string;
  role: string;
  width: number;
  height: number;
  dataUrl: string;
}

declare global {
  interface Window {
    chrome?: {
      webview?: {
        postMessage(message: unknown): void;
        addEventListener(
          type: "message",
          listener: (ev: { data: unknown }) => void,
        ): void;
        removeEventListener(
          type: "message",
          listener: (ev: { data: unknown }) => void,
        ): void;
      };
    };
  }
}

/** Host-initiated events (the host pushes a model after an OS drag-and-drop). */
export interface HostEvent {
  type: "modelLoaded";
  result: BridgeOpenResult;
}

export function onHostEvent(handler: (event: HostEvent) => void): () => void {
  const listener = (ev: { data: unknown }) => {
    const data = ev.data as HostEvent | undefined;
    if (data?.type === "modelLoaded") handler(data);
  };
  window.chrome?.webview?.addEventListener("message", listener);
  return () => window.chrome?.webview?.removeEventListener("message", listener);
}

class HostBridge implements Bridge {
  get available(): boolean {
    return typeof window.chrome?.webview !== "undefined";
  }

  private seq = 0;
  private pending = new Map<number, { resolve: (v: unknown) => void; reject: (e: Error) => void }>();

  constructor() {
    window.chrome?.webview?.addEventListener("message", (ev) => {
      const data = ev.data as { id?: number; error?: string; result?: unknown };
      if (data?.id === undefined) return;
      const entry = this.pending.get(data.id);
      if (!entry) return;
      this.pending.delete(data.id);
      if (data.error) entry.reject(new Error(data.error));
      else entry.resolve(data.result);
    });
  }

  private call<T>(method: string, args?: unknown): Promise<T> {
    if (!this.available) return Promise.reject(new Error("Host bridge unavailable"));
    const id = ++this.seq;
    return new Promise<T>((resolve, reject) => {
      this.pending.set(id, { resolve: resolve as (v: unknown) => void, reject });
      window.chrome!.webview!.postMessage({ id, method, args });
      setTimeout(() => {
        if (this.pending.has(id)) {
          this.pending.delete(id);
          reject(new Error(`Host call '${method}' timed out`));
        }
      }, 30000);
    });
  }

  openFile(): Promise<BridgeOpenResult> {
    return this.call<BridgeOpenResult>("openFile").catch((err: Error) => ({
      ok: false,
      error: err.message,
    }));
  }

  openPath(path: string): Promise<BridgeOpenResult> {
    if (!this.available) return Promise.resolve({ ok: false, error: "Host bridge unavailable" });
    return this.call<BridgeOpenResult>("openPath", path).catch((err: Error) => ({
      ok: false,
      error: err.message,
    }));
  }

  openDroppedFile(name: string, base64: string): Promise<BridgeOpenResult> {
    if (!this.available) return Promise.resolve({ ok: false, error: "Host bridge unavailable" });
    return this.call<BridgeOpenResult>("openDroppedFile", { name, base64 }).catch((err: Error) => ({
      ok: false,
      error: err.message,
    }));
  }

  /**
   * Post the dropped File with `postMessageWithAdditionalObjects`. The host then
   * receives a CoreWebView2File with the absolute path - the only reliable way
   * to get the path of a file dropped from Explorer.
   */
  sendDroppedFile(file: File): Promise<boolean> {
    const webview = window.chrome?.webview as
      | { postMessageWithAdditionalObjects?: (msg: unknown, objs: unknown[]) => void }
      | undefined;
    if (!this.available || !webview?.postMessageWithAdditionalObjects) {
      return Promise.resolve(false);
    }

    try {
      webview.postMessageWithAdditionalObjects({ type: "fileDropped" }, [file]);
      return Promise.resolve(true);
    } catch {
      return Promise.resolve(false);
    }
  }

  getSettings(): Promise<BridgeSettings> {
    return this.call<BridgeSettings>("getSettings");
  }

  saveSettings(settings: BridgeSettings): Promise<BridgeSettings> {
    return this.call<BridgeSettings>("saveSettings", settings);
  }

  runDoctor(): Promise<BridgeCheckResult[]> {
    return this.call<BridgeCheckResult[]>("runDoctor");
  }

  pickDirectory(): Promise<string | null> {
    return this.call<string | null>("pickDirectory");
  }

  detectDefaults(): Promise<BridgeSettings> {
    return this.call<BridgeSettings>("detectDefaults");
  }

  revealInExplorer(path: string): Promise<boolean> {
    if (!this.available) return Promise.resolve(false);
    return this.call<boolean>("revealInExplorer", path).catch(() => false);
  }

  windowAction(action: "minimize" | "maximize" | "close"): Promise<boolean> {
    if (!this.available) return Promise.resolve(false);
    return this.call<boolean>("windowAction", action);
  }

  log(message: string): Promise<boolean> {
    if (!this.available) return Promise.resolve(false);
    return this.call<boolean>("log", message).catch(() => false);
  }

  detectSource(path: string): Promise<BridgeDetectResult> {
    return this.call<BridgeDetectResult>("detectSource", path);
  }

  convert(request: BridgeConvertRequest): Promise<BridgeConvertResult> {
    // Conversions take seconds to a minute; no 30s call timeout here.
    if (!this.available) return Promise.resolve({ ok: false, error: "Host bridge unavailable" });
    const id = ++this.seq;
    return new Promise<BridgeConvertResult>((resolve, reject) => {
      this.pending.set(id, { resolve: resolve as (v: unknown) => void, reject });
      window.chrome!.webview!.postMessage({ id, method: "convert", args: request });
    });
  }

  openFolder(path: string): Promise<boolean> {
    if (!this.available) return Promise.resolve(false);
    return this.call<boolean>("openFolder", path).catch(() => false);
  }

  pickFile(): Promise<string | null> {
    return this.call<string | null>("pickFile");
  }

  getGeneratedMaps(modelPath: string): Promise<BridgeGeneratedMap[]> {
    return this.call<BridgeGeneratedMap[]>("getGeneratedMaps", modelPath).catch(() => []);
  }

  getInstallGuide(installTxtPath: string): Promise<string | null> {
    return this.call<string | null>("getInstallGuide", installTxtPath).catch(() => null);
  }

  checkReadiness(path: string, target?: string): Promise<BridgeReadinessCheck[]> {
    return this.call<BridgeReadinessCheck[]>("checkReadiness", { path, target }).catch(() => []);
  }

  stageGlb(path: string): Promise<BridgeOpenResult> {
    return this.call<BridgeOpenResult>("stageGlb", path).catch((err: Error) => ({
      ok: false,
      error: err.message,
    }));
  }

  getHandlingPreview(vehicleName: string): Promise<BridgeHandlingPreview> {
    return this.call<BridgeHandlingPreview>("getHandlingPreview", vehicleName).catch((err: Error) => ({
      ok: false,
      error: err.message,
    }));
  }

  analyzeTuning(sourcePath: string): Promise<BridgeTuningAnalysis> {
    return this.call<BridgeTuningAnalysis>("analyzeTuning", sourcePath).catch((err: Error) => ({
      ok: false,
      error: err.message,
    }));
  }

  getLiveryPreview(sourcePath: string): Promise<BridgeLiveryPreview> {
    return this.call<BridgeLiveryPreview>("getLiveryPreview", sourcePath).catch((err: Error) => ({
      ok: false,
      error: err.message,
    }));
  }

  generateDamage(sourcePath: string, severity?: string): Promise<BridgeGenerateDamageResult> {
    return this.call<BridgeGenerateDamageResult>("generateDamage", { path: sourcePath, severity }).catch((err: Error) => ({
      ok: false,
      error: err.message,
    }));
  }
}

export const bridge: Bridge = new HostBridge();

/** Dev-browser fallback: build a BridgeOpenResult from a dropped/selected .glb file. */
export async function openLocalGlbFile(file: File): Promise<BridgeOpenResult> {
  if (!/\.(glb|gltf)$/i.test(file.name)) {
    return { ok: false, error: `Unsupported file type: ${file.name}. Drop a .glb or .gltf.` };
  }
  const url = URL.createObjectURL(file);
  return { ok: true, glbUrl: url, fileName: file.name };
}
