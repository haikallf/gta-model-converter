import {
  DEFAULT_TOGGLES,
  DEFAULT_PAINTS,
  Viewer,
  type ViewerToggles,
  type ViewerLightPreset,
  type LoadedInfo,
  isDamaged,
  variantBaseName,
  classifyPart,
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
          <button class="tool-btn" data-toggle="wireframe" aria-pressed="false" data-tip="Wireframe" aria-label="Wireframe">
            <svg class="icon" viewBox="0 0 24 24" fill="none"><path d="M4 8l8-4 8 4-8 4z"/><path d="M4 8v8l8 4 8-4V8"/><path d="M4 8l8 4 8-4"/></svg>
          </button>
          <button class="tool-btn" data-toggle="textures" aria-pressed="true" data-tip="Textures" aria-label="Textures">
            <svg class="icon" viewBox="0 0 24 24" fill="none"><rect x="4" y="4" width="16" height="16" rx="2"/><path d="M4 10h16M4 15h16M10 4v16M15 4v16"/></svg>
          </button>
          <button class="tool-btn" data-toggle="normals" aria-pressed="false" data-tip="Normals" aria-label="Normals view">
            <svg class="icon" viewBox="0 0 24 24" fill="none"><circle cx="12" cy="12" r="3"/><path d="M12 3v4M12 17v4M3 12h4M17 12h4"/></svg>
          </button>
          <button class="tool-btn" data-toggle="bones" aria-pressed="false" data-tip="Bones" aria-label="Bones">
            <svg class="icon" viewBox="0 0 24 24" fill="none"><circle cx="6" cy="7" r="2"/><circle cx="18" cy="7" r="2"/><circle cx="6" cy="17" r="2"/><circle cx="18" cy="17" r="2"/><circle cx="12" cy="12" r="1.5"/><path d="M8 7h2.5M15.5 7H16M6 9v6M18 9v6M8 17h2.5"/></svg>
          </button>
          <button class="tool-btn" data-toggle="boundingBox" aria-pressed="false" data-tip="Bounds" aria-label="Bounding box">
            <svg class="icon" viewBox="0 0 24 24" fill="none"><path d="M4 8l8-4 8 4-8 4z"/><path d="M4 8v8l8 4 8-4V8"/></svg>
          </button>
          <button class="tool-btn" data-toggle="damaged" aria-pressed="false" data-tip="Damaged" aria-label="Damaged variants">
            <svg class="icon" viewBox="0 0 24 24" fill="none"><path d="M12 3l8 4.5v9L12 21l-8-4.5v-9z"/><path d="M12 12l8-4.5M12 12v9M12 12L4 7.5"/></svg>
          </button>
          <button class="tool-btn" data-toggle="grid" aria-pressed="true" data-tip="Grid" aria-label="Grid">
            <svg class="icon" viewBox="0 0 24 24" fill="none"><path d="M4 4h16v16H4z"/><path d="M4 10h16M4 15h16M10 4v16M15 4v16"/></svg>
          </button>
          <button class="tool-btn" data-toggle="groundShadow" aria-pressed="true" data-tip="Shadow" aria-label="Ground shadow">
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
        <div class="empty-state" id="empty-state">
          <div class="empty-state-icon">
            <svg class="icon" style="width:24px;height:24px" viewBox="0 0 24 24" fill="none"><path d="M4 8l8-4 8 4-8 4z"/><path d="M4 8v8l8 4 8-4V8"/><path d="M4 8l8 4 8-4"/></svg>
          </div>
          <div class="empty-state-title">No model loaded</div>
          <div class="empty-state-sub">Open a DFF or drop a .glb here</div>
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

  // The page can be hidden (another tab is shown); the canvas loses its size
  // while hidden, so it must be resized again when the page comes back.
  document.addEventListener("vf:page-shown", (e) => {
    if ((e as CustomEvent<{ page: string }>).detail?.page !== "viewer") return;
    // The canvas lost its size while hidden; resize it back. The camera keeps
    // the user's viewpoint (no auto-framing on tab switches).
    viewer.resize();
  });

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

  // Drag & drop. The drop handler is on the whole page (not just the canvas), so a
  // file can be dropped anywhere. In the app the page receives the drop (WebView2
  // forwards it) and the path goes to the host, so the engine reads the real
  // format (.dff/.txd). In the browser only a blob URL is possible.
  const stage = root.querySelector("#stage") as HTMLElement;
  const dropzone = root.querySelector("#dropzone") as HTMLElement;
  const page = root.querySelector(".viewer-page") as HTMLElement;

  const showDropzone = (on: boolean) => dropzone.classList.toggle("active", on);

  for (const target of [page, stage]) {
    target.addEventListener("dragover", (e) => {
      e.preventDefault();
      showDropzone(true);
    });
    target.addEventListener("dragleave", (e) => {
      // Only hide when the pointer really left the page.
      if (e.target === target) showDropzone(false);
    });
  }
  page.addEventListener("dragend", () => showDropzone(false));

  page.addEventListener("drop", (e) => {
    e.preventDefault();
    showDropzone(false);
    const file = e.dataTransfer?.files[0];
    void bridge.log(`drop event: ${file?.name ?? "(no file)"} path=${(file as (File & { path?: string }) | undefined)?.path ?? "(none)"}`);
    if (!file) return;

    // Best case: hand the File to the host. WebView2 turns it into a
    // CoreWebView2File with the absolute path.
    if (bridge.available) {
      void bridge.sendDroppedFile(file).then((sent) => {
        if (sent) return;
        return sendBytes(file);
      });
      return;
    }

    // Browser fallback: only a blob URL is possible, so the file must be a glb.
    void openLocalGlbFile(file).then((r) => {
      if (r.ok && r.glbUrl) void load(r.glbUrl, file.name);
      else if (r.error) toast(r.error);
    });
  });

  /** Fallback: send the file bytes to the host (used when no path is available). */
  async function sendBytes(file: File): Promise<void> {
    try {
      const base64 = await fileToBase64(file);
      const res = await bridge.openDroppedFile(file.name, base64);
      if (res.ok && res.glbUrl) {
        void load(res.glbUrl, res.fileName ?? file.name);
        if (res.reportWarnings?.length) showWarnings(res.reportWarnings);
      } else if (res.error) {
        toast(res.error);
      }
    } catch (err) {
      toast(String(err));
    }
  }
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
      const names: string[] = [];
      gltfScene.traverse((obj) => {
        if (!obj.name || (obj as { isMesh?: boolean }).isMesh === true) return;
        if (obj.name.includes("geometry_") || obj.name === "vf_basis") return;
        names.push(obj.name);
      });
      partRows = names.map((n) => ({
        name: n,
        visible: true,
        damaged: isDamaged(n),
      }));
    }

    if (partRows.length === 0) {
      treeEl.innerHTML = `<div class="empty" style="padding:var(--sp-4)">No parts</div>`;
      return;
    }

    // Group by variant base (bonnet_dummy + bonnet_dam together), then by tag.
    const byVariant = new Map<string, typeof partRows>();
    const variantOrder: string[] = [];
    for (const row of partRows) {
      const base = variantBaseName(row.name);
      if (!byVariant.has(base)) {
        byVariant.set(base, []);
        variantOrder.push(base);
      }
      byVariant.get(base)!.push(row);
    }

    const byTag = new Map<string, { label: string; items: [string, typeof partRows][] }>();
    const tagOrder: string[] = [];
    for (const base of variantOrder) {
      const tag = classifyPart(base);
      const label = PART_GROUP_LABELS[tag] ?? "Misc";
      if (!byTag.has(label)) {
        byTag.set(label, { label, items: [] });
        tagOrder.push(label);
      }
      byTag.get(label)!.items.push([base, byVariant.get(base)!]);
    }

    const makeEye = (visible: boolean) => eyeIcon(visible);

    const makeTreeRow = (row: (typeof partRows)[number], indent: boolean): HTMLElement => {
      const el = document.createElement("div");
      el.className = "tree-row" + (indent ? " tree-row-child" : "") + (row.damaged ? " damaged" : "");
      el.setAttribute("role", "treeitem");
      const badge = row.damaged
        ? `<span class="tree-badge">dam</span>`
        : "";
      el.innerHTML = `<span class="tree-name">${escapeHtml(row.name)}${badge}</span>
        <button class="tree-eye" aria-label="Toggle visibility" title="Show or hide">${makeEye(row.visible)}</button>`;
      el.addEventListener("click", () => {
        for (const other of treeEl.querySelectorAll(".tree-row")) other.classList.remove("selected");
        el.classList.add("selected");
        viewer.highlightPart(row.name);
      });
      el.querySelector(".tree-eye")?.addEventListener("click", (e) => {
        e.stopPropagation();
        row.visible = !row.visible;
        viewer.setPartVisible(row.name, row.visible);
        (e.currentTarget as HTMLElement).innerHTML = makeEye(row.visible);
        (e.currentTarget as HTMLElement).classList.toggle("off", !row.visible);
      });
      return el;
    };

    for (const label of tagOrder) {
      const group = byTag.get(label)!;
      const groupEl = document.createElement("div");
      groupEl.className = "tree-group";

      const header = document.createElement("button");
      header.className = "tree-group-header";
      header.setAttribute("aria-expanded", "true");
      header.innerHTML = `<svg class="icon tree-caret" style="width:12px;height:12px" viewBox="0 0 24 24" fill="none"><path d="M9 6l6 6-6 6"/></svg>
        <span>${escapeHtml(label)}</span>
        <span class="tree-count">${group.items.reduce((acc, [, rows]) => acc + rows.length, 0)}</span>`;
      const body = document.createElement("div");
      body.className = "tree-group-body";
      header.addEventListener("click", () => {
        const open = header.getAttribute("aria-expanded") === "true";
        header.setAttribute("aria-expanded", String(!open));
        body.style.display = open ? "none" : "";
      });
      groupEl.append(header, body);

      for (const [base, rows] of group.items) {
        if (rows.length === 1) {
          body.appendChild(makeTreeRow(rows[0], false));
          continue;
        }

        // A variant family (bonnet_dummy + bonnet_dam): its own collapsible node.
        const family = document.createElement("div");
        family.className = "tree-family";
        const famHeader = document.createElement("button");
        famHeader.className = "tree-row tree-row-family";
        famHeader.setAttribute("aria-expanded", "true");
        famHeader.innerHTML = `<svg class="icon tree-caret" style="width:12px;height:12px" viewBox="0 0 24 24" fill="none"><path d="M9 6l6 6-6 6"/></svg>
          <span class="tree-name">${escapeHtml(base)}</span>
          <span class="tree-count">${rows.length}</span>`;
        const famBody = document.createElement("div");
        famBody.className = "tree-family-body";
        famHeader.addEventListener("click", () => {
          const open = famHeader.getAttribute("aria-expanded") === "true";
          famHeader.setAttribute("aria-expanded", String(!open));
          famBody.style.display = open ? "none" : "";
        });
        family.append(famHeader, famBody);
        for (const row of rows) {
          famBody.appendChild(makeTreeRow(row, true));
        }
        body.appendChild(family);
      }

      treeEl.appendChild(groupEl);
    }
  }
}

const PART_GROUP_LABELS: Record<string, string> = {
  chassis: "Chassis",
  wheel: "Wheels",
  door: "Doors",
  bonnet: "Bonnet & Boot",
  bumper: "Bumpers",
  light: "Lights",
  glass: "Glass",
  misc: "Misc",
};

function eyeIcon(visible: boolean): string {
  return visible
    ? '<svg class="icon" style="width:14px;height:14px" viewBox="0 0 24 24" fill="none"><path d="M2 12s3.5-6 10-6 10 6 10 6-3.5 6-10 6S2 12 2 12z"/><circle cx="12" cy="12" r="2.5"/></svg>'
    : '<svg class="icon" style="width:14px;height:14px" viewBox="0 0 24 24" fill="none"><path d="M2 12s3.5-6 10-6 10 6 10 6-3.5 6-10 6S2 12 2 12z"/><path d="M4 4l16 16"/></svg>';
}

function iconOk(): string {
  return '<svg class="icon" style="width:14px;height:14px" viewBox="0 0 24 24" fill="none"><path d="M4 9l4 4 8-8"/></svg>';
}

/** Read a dropped file as base64 (fallback when the OS gives no path). */
async function fileToBase64(file: File): Promise<string> {
  const buffer = await file.arrayBuffer();
  const bytes = new Uint8Array(buffer);
  let binary = "";
  const chunk = 0x8000;
  for (let i = 0; i < bytes.length; i += chunk) {
    binary += String.fromCharCode(...bytes.subarray(i, i + chunk));
  }
  return btoa(binary);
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

