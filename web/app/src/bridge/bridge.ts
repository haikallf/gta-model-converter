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
  checks?: BridgeCheckResult[];
  reportWarnings?: BridgeCheckResult[];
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
