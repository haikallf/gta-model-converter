import {
  DEFAULT_TOGGLES,
  DEFAULT_PAINTS,
  Viewer,
  type ViewerToggles,
  type ViewerLightPreset,
  type LoadedInfo,
} from "@vehicleforge/viewer";
import { bridge, openLocalGlbFile, onHostEvent, type BridgeOpenResult } from "../bridge/bridge.js";

const html = String.raw;

interface PartRowState {
  name: string;
  visible: boolean;
  damaged: boolean;
}

export function renderViewerPage(root: HTMLElement): void {
  root.innerHTML = html`
    <div class="viewer-page">
      <div class="viewer-stage" id="stage">
        <canvas class="viewer-canvas" id="canvas" aria-label="3D model viewport"></canvas>
        <div class="viewer-toolbar glass" role="toolbar" aria-label="Viewer tools">
          <button class="tool-btn" data-toggle="wireframe" aria-pressed="false" title="Wireframe" aria-label="Wireframe">
            <svg class="icon" viewBox="0 0 24 24" fill="none"><path d="M4 8l8-4 8 4-8 4z"/><path d="M4 8v8l8 4 8-4V8"/><path d="M4 8l8 4 8-4"/></svg>
          </button>
          <button class="tool-btn" data-toggle="textures" aria-pressed="true" title="Textures" aria-label="Textures">
            <svg class="icon" viewBox="0 0 24 24" fill="none"><rect x="4" y="4" width="16" height="16" rx="2"/><path d="M4 10h16M4 15h16M10 4v16M15 4v16"/></svg>
          </button>
          <button class="tool-btn" data-toggle="normals" aria-pressed="false" title="Normals view" aria-label="Normals view">
            <svg class="icon" viewBox="0 0 24 24" fill="none"><circle cx="12" cy="12" r="3"/><path d="M12 3v4M12 17v4M3 12h4M17 12h4"/></svg>
          </button>
          <button class="tool-btn" data-toggle="bones" aria-pressed="false" title="Bones" aria-label="Bones">
            <svg class="icon" viewBox="0 0 24 24" fill="none"><circle cx="6" cy="7" r="2"/><circle cx="18" cy="7" r="2"/><circle cx="6" cy="17" r="2"/><circle cx="18" cy="17" r="2"/><circle cx="12" cy="12" r="1.5"/><path d="M8 7h2.5M15.5 7H16M6 9v6M18 9v6M8 17h2.5"/></svg>
          </button>
          <button class="tool-btn" data-toggle="boundingBox" aria-pressed="false" title="Bounding box" aria-label="Bounding box">
            <svg class="icon" viewBox="0 0 24 24" fill="none"><path d="M4 8l8-4 8 4-8 4z"/><path d="M4 8v8l8 4 8-4V8"/></svg>
          </button>
          <button class="tool-btn" data-toggle="damaged" aria-pressed="false" title="Damaged variants" aria-label="Damaged variants">
            <svg class="icon" viewBox="0 0 24 24" fill="none"><path d="M12 3l8 4.5v9L12 21l-8-4.5v-9z"/><path d="M12 12l8-4.5M12 12v9M12 12L4 7.5"/></svg>
          </button>
          <button class="tool-btn" data-toggle="grid" aria-pressed="true" title="Grid" aria-label="Grid">
            <svg class="icon" viewBox="0 0 24 24" fill="none"><path d="M4 4h16v16H4z"/><path d="M4 10h16M4 15h16M10 4v16M15 4v16"/></svg>
          </button>
          <button class="tool-btn" data-toggle="groundShadow" aria-pressed="true" title="Ground shadow" aria-label="Ground shadow">
            <svg class="icon" viewBox="0 0 24 24" fill="none"><ellipse cx="12" cy="18" rx="6" ry="2"/><path d="M8 15l4-6 4 6" /></svg>
          </button>
          <span class="divider" style="width:1px;height:20px;background:var(--line);margin:0 4px"></span>
          <select class="select" id="light-preset" aria-label="Light preset" style="min-height:36px;height:36px">
            <option value="studio" selected>Studio</option>
            <option value="outdoor">Outdoor</option>
            <option value="top">Top</option>
          </select>
        </div>
        <div class="dropzone" id="dropzone">Drop a .glb file to view it</div>
        <div class="empty" id="empty-state" style="position:absolute;inset:0">
          <svg class="icon" style="width:32px;height:32px" viewBox="0 0 24 24" fill="none"><path d="M4 8l8-4 8 4-8 4z"/><path d="M4 8v8l8 4 8-4V8"/></svg>
          <div class="empty-title">No model loaded</div>
          <div>Open a DFF or drop a .glb here</div>
          <button class="btn btn-primary" id="empty-open">Open file</button>
        </div>
      </div>
      <aside class="side-panel" aria-label="Model panels">
        <div class="side-tabs tabs">
          <button class="tab" data-tab="parts" aria-selected="true">Parts</button>
          <button class="tab" data-tab="info" aria-selected="false">Info</button>
        </div>
        <div id="tab-parts" class="part-tree" role="tree" aria-label="Part tree">
          <div class="empty" style="padding:var(--sp-4)">Load a model to see its parts</div>
        </div>
        <div id="tab-info" class="info-panel" hidden>
          <div class="info-grid" id="info-grid"></div>
          <div class="paint-row">
            <label for="paint-primary">Primary paint</label>
            <input type="color" id="paint-primary" value="${DEFAULT_PAINTS.Primary}" />
          </div>
          <div class="paint-row">
            <label for="paint-secondary">Secondary paint</label>
            <input type="color" id="paint-secondary" value="${DEFAULT_PAINTS.Secondary}" />
          </div>
          <div id="report-warnings"></div>
        </div>
      </aside>
    </div>
  `;

  const canvas = root.querySelector("#canvas") as HTMLCanvasElement;
  const fpsChip = document.querySelector("#status-fps") as HTMLElement | null;
  const fileStatus = document.querySelector("#status-file") as HTMLElement | null;

  const viewer = new Viewer(canvas, {
    onStats: (fps) => {
      if (fpsChip) {
        fpsChip.hidden = false;
        fpsChip.textContent = `${fps} fps`;
      }

      // D18: in auto mode, drop the glass surfaces when the frame rate falls below 60.
      const glass = document.documentElement.dataset.glass ?? "auto";
      if (glass === "auto") {
        const low = fps < 60;
        const current = document.documentElement.dataset.glassDisabled === "true";
        if (low !== current) {
          document.documentElement.dataset.glassDisabled = String(low);
        }
      }
    },
    onError: (msg) => toast(msg),
    onLoaded: (info) => renderInfo(info),
  });

  const ro = new ResizeObserver(() => viewer.resize());
  ro.observe(canvas.parentElement as HTMLElement);

  // Expose the viewer for diagnostics and automated checks.
  (window as unknown as { vfViewer: Viewer }).vfViewer = viewer;

  // Toolbar toggles
  let toggles: ViewerToggles = { ...DEFAULT_TOGGLES };
  for (const btn of root.querySelectorAll<HTMLButtonElement>("[data-toggle]")) {
    btn.addEventListener("click", () => {
      const key = btn.dataset.toggle as keyof ViewerToggles;
      toggles = { ...toggles, [key]: !toggles[key] };
      btn.setAttribute("aria-pressed", String(toggles[key]));
      if (key === "bones") viewer.setBonesVisible(toggles.bones);
      else viewer.setToggles({ [key]: toggles[key] });
    });
  }

  const lightSelect = root.querySelector("#light-preset") as HTMLSelectElement;
  lightSelect.addEventListener("change", () =>
    viewer.setLightPreset(lightSelect.value as ViewerLightPreset),
  );

  // Paint colours
  for (const input of root.querySelectorAll<HTMLInputElement>("input[type=color]")) {
    input.addEventListener("input", () => {
      viewer.applyPaint({
        Primary: (root.querySelector("#paint-primary") as HTMLInputElement).value,
        Secondary: (root.querySelector("#paint-secondary") as HTMLInputElement).value,
      });
    });
  }

  // Tabs
  for (const tab of root.querySelectorAll<HTMLButtonElement>(".tab")) {
    tab.addEventListener("click", () => {
      for (const t of root.querySelectorAll<HTMLButtonElement>(".tab")) {
        t.setAttribute("aria-selected", String(t === tab));
      }
      (root.querySelector("#tab-parts") as HTMLElement).hidden = tab.dataset.tab !== "parts";
      (root.querySelector("#tab-info") as HTMLElement).hidden = tab.dataset.tab !== "info";
    });
  }

  // Part tree state
  let partRows: PartRowState[] = [];

  // Opening files
  const openViaBridge = async (): Promise<void> => {
    if (!bridge.available) return;
    try {
      const res = await bridge.openFile();
      if (res.ok && res.glbUrl) {
        await load(res.glbUrl, res.fileName ?? "model");
        if (res.reportWarnings) showWarnings(res.reportWarnings);
      } else if (res.error) {
        toast(res.error);
      }
    } catch (err) {
      toast(err instanceof Error ? err.message : String(err));
    }
  };

  async function load(url: string, name: string): Promise<void> {
    void bridge.log(`load ${name} from ${url}`);
    (root.querySelector("#empty-state") as HTMLElement).hidden = true;
    if (fileStatus) fileStatus.textContent = name;
    try {
      await viewer.loadGlb(url);
      void bridge.log(`loaded ${name}`);
    } catch (err) {
      void bridge.log(`load failed ${name}: ${String(err)}`);
      (root.querySelector("#empty-state") as HTMLElement).hidden = false;
      if (fileStatus) fileStatus.textContent = "";
    }
  }

  document.addEventListener("vf:open", () => void openViaBridge());
  root.querySelector("#empty-open")?.addEventListener("click", () => void openViaBridge());

  // Dev fallback: file input + drag/drop of .glb
  const fileInput = document.createElement("input");
  fileInput.type = "file";
  fileInput.accept = ".glb,.gltf";
  fileInput.hidden = true;
  root.appendChild(fileInput);
  fileInput.addEventListener("change", () => {
    const f = fileInput.files?.[0];
    if (f) void openLocalGlbFile(f).then((r: BridgeOpenResult) => {
      if (r.ok && r.glbUrl) void load(r.glbUrl, r.fileName ?? f.name);
    });
  });
  root.querySelector("#empty-open")?.addEventListener("click", () => !bridge.available && fileInput.click());

  // Drag & drop (host passes the path through a vf:open-path event in WebView2)
  const stage = root.querySelector("#stage") as HTMLElement;
  const dropzone = root.querySelector("#dropzone") as HTMLElement;
  stage.addEventListener("dragover", (e) => {
    e.preventDefault();
    dropzone.classList.add("active");
  });
  stage.addEventListener("dragleave", () => dropzone.classList.remove("active"));
  stage.addEventListener("drop", (e) => {
    e.preventDefault();
    dropzone.classList.remove("active");
    const custom = (e as unknown as CustomEvent<{ path: string }>).detail;
    if (custom?.path) {
      void load(custom.path, custom.path.split(/[\\/]/).pop() ?? "model");
      return;
    }
    const file = e.dataTransfer?.files[0];
    if (file) {
      void openLocalGlbFile(file).then((r) => {
        if (r.ok && r.glbUrl) void load(r.glbUrl, file.name);
      });
    }
  });
  document.addEventListener("vf:open-path", (e) => {
    const detail = (e as unknown as CustomEvent<{ path: string; url?: string }>).detail;
    if (detail?.url) void load(detail.url, detail.path.split(/[\\/]/).pop() ?? "model");
  });

  // The host pushes a model after an OS drag-and-drop or a --open argument.
  onHostEvent((event) => {
    void bridge.log(`host event modelLoaded: ok=${event.result?.ok} url=${event.result?.glbUrl ?? "-"}`);
    const result = event.result;
    if (result.ok && result.glbUrl) {
      void load(result.glbUrl, result.fileName ?? "model");
      if (result.reportWarnings?.length) {
        showWarnings(result.reportWarnings);
      }
    } else if (result.error) {
      toast(result.error);
    }
  });

  function showWarnings(warnings: { level: string; code: string; message: string }[]): void {
    const box = root.querySelector("#report-warnings") as HTMLElement;
    box.innerHTML = "";
    if (warnings.length === 0) {
      box.innerHTML = `<div class="check-line status status-ok">${iconOk()}<span>No warnings</span></div>`;
      return;
    }
    for (const w of warnings) {
      const row = document.createElement("div");
      row.className = "report-row";
      row.innerHTML = `${iconFor(w.level)}<span class="report-code">${escapeHtml(w.code)}</span>
        <span>${escapeHtml(w.message)}</span>`;
      box.appendChild(row);
    }
  }

  // Info + part tree rendering
  function renderInfo(info: LoadedInfo): void {
    const grid = root.querySelector("#info-grid") as HTMLElement;
    grid.innerHTML = "";
    const rows: [string, string | number][] = [
      ["Triangles", info.triangles.toLocaleString()],
      ["Materials", info.materials.toLocaleString()],
      ["Textures", info.textures.toLocaleString()],
      ["Nodes", info.nodes.toLocaleString()],
      ["Paint parts", info.paintMaterials.toLocaleString()],
    ];
    for (const [k, v] of rows) {
      const key = document.createElement("span");
      key.className = "info-key";
      key.textContent = k;
      const val = document.createElement("span");
      val.className = "info-val";
      val.textContent = String(v);
      grid.append(key, val);
    }
    renderPartTree();
  }

  function renderPartTree(): void {
    const treeEl = root.querySelector("#tab-parts") as HTMLElement;
    treeEl.innerHTML = "";
    partRows = [];

    const gltfScene = viewer.getModel();
    if (gltfScene) {
      // The exporter emits one node per SA frame and one mesh per geometry+material.
      // The tree shows the frames, so generated mesh names are skipped.
      const names: string[] = [];
      gltfScene.traverse((obj) => {
        if (!obj.name || (obj as { isMesh?: boolean }).isMesh === true) return;
        if (obj.name.includes("geometry_") || obj.name === "vf_basis") return;
        names.push(obj.name);
      });
      partRows = names.map((n) => ({
        name: n,
        visible: true,
        damaged: /_dam$/i.test(n),
      }));
    }

    if (partRows.length === 0) {
      treeEl.innerHTML = `<div class="empty" style="padding:var(--sp-4)">No parts</div>`;
      return;
    }
    for (const row of partRows) {
      const el = document.createElement("div");
      el.className = "tree-row" + (row.damaged ? " damaged" : "");
      el.setAttribute("role", "treeitem");
      el.innerHTML = `<span class="tree-name">${escapeHtml(row.name)}</span>
        <button class="tree-eye" aria-label="Toggle visibility" title="Show or hide">${eyeIcon(row.visible)}</button>`;
      el.addEventListener("click", () => {
        for (const other of treeEl.querySelectorAll(".tree-row")) other.classList.remove("selected");
        el.classList.add("selected");
        viewer.highlightPart(row.name);
      });
      el.querySelector(".tree-eye")?.addEventListener("click", (e) => {
        e.stopPropagation();
        row.visible = !row.visible;
        viewer.setPartVisible(row.name, row.visible);
        (e.currentTarget as HTMLElement).innerHTML = eyeIcon(row.visible);
        (e.currentTarget as HTMLElement).classList.toggle("off", !row.visible);
      });
      treeEl.appendChild(el);
    }
  }
}

function eyeIcon(visible: boolean): string {
  return visible
    ? '<svg class="icon" style="width:14px;height:14px" viewBox="0 0 24 24" fill="none"><path d="M2 12s3.5-6 10-6 10 6 10 6-3.5 6-10 6S2 12 2 12z"/><circle cx="12" cy="12" r="2.5"/></svg>'
    : '<svg class="icon" style="width:14px;height:14px" viewBox="0 0 24 24" fill="none"><path d="M2 12s3.5-6 10-6 10 6 10 6-3.5 6-10 6S2 12 2 12z"/><path d="M4 4l16 16"/></svg>';
}

function iconOk(): string {
  return '<svg class="icon" style="width:14px;height:14px" viewBox="0 0 24 24" fill="none"><path d="M4 9l4 4 8-8"/></svg>';
}

function iconFor(level: string): string {
  if (level === "Error") {
    return '<svg class="icon" style="width:14px;height:14px" viewBox="0 0 24 24" fill="none"><circle cx="12" cy="12" r="8"/><path d="M9 9l6 6M15 9l-6 6"/></svg>';
  }

  if (level === "Warning") {
    return '<svg class="icon" style="width:14px;height:14px" viewBox="0 0 24 24" fill="none"><path d="M12 4l9 16H3z"/><path d="M12 11v4"/></svg>';
  }

  return iconOk();
}

function escapeHtml(s: string): string {
  return s.replace(/[&<>"']/g, (c) =>
    ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[c] ?? c,
  );
}

function toast(message: string): void {
  const t = document.createElement("div");
  t.className = "toast";
  t.setAttribute("role", "status");
  t.textContent = message;
  t.style.position = "fixed";
  t.style.bottom = "40px";
  t.style.left = "50%";
  t.style.translate = "-50% 0";
  t.style.zIndex = "3000";
  document.body.appendChild(t);
  setTimeout(() => t.remove(), 4000);
}
