import {
  DEFAULT_TOGGLES,
  DEFAULT_PAINTS,
  Viewer,
  type ViewerToggles,
  type ViewerLightPreset,
  type LoadedInfo,
  type CameraPreset,
  type LiveryMode,
  isDamaged,
  variantBaseName,
  classifyPart,
} from "@vehicleforge/viewer";
import { bridge, openLocalGlbFile, onHostEvent, type BridgeOpenResult } from "../bridge/bridge.js";
import { renderConvertTab } from "./convertTab.js";
import { iconMarkup, iconSized, eyeIcon, type IconName } from "../icons/icons.js";
import { toast } from "../ui/overlay.js";
import { stagger } from "../ui/motion.js";

const html = String.raw;

interface PartRowState {
  name: string;
  visible: boolean;
  damaged: boolean;
}

interface ToolDef {
  toggle: keyof ViewerToggles;
  tip: string;
  icon: IconName;
  defaultOn?: boolean;
}

const SHADING_TOOLS: ToolDef[] = [
  { toggle: "textures", tip: "Textured", icon: "grid", defaultOn: true },
  { toggle: "wireframe", tip: "Wireframe", icon: "wireframe" },
  { toggle: "normals", tip: "Normals", icon: "normals" },
];

const OVERLAY_TOOLS: ToolDef[] = [
  { toggle: "bones", tip: "Bones", icon: "bones" },
  { toggle: "boundingBox", tip: "Bounds", icon: "box" },
  { toggle: "grid", tip: "Grid", icon: "grid", defaultOn: true },
  { toggle: "groundShadow", tip: "Shadow", icon: "layers", defaultOn: true },
  { toggle: "damaged", tip: "Damaged", icon: "warn" },
];

/** Camera presets (4.3): icons only, tooltip carries the name. */
const CAMERA_PRESETS: { id: CameraPreset; tip: string; icon: IconName }[] = [
  { id: "front", tip: "Front", icon: "panel-right" },
  { id: "side", tip: "Side", icon: "panel-left" },
  { id: "top", tip: "Top", icon: "grid" },
  { id: "three-quarter", tip: "Three-quarter", icon: "cube" },
  { id: "frame", tip: "Frame model", icon: "maximize" },
];

export function renderViewerPage(root: HTMLElement): void {
  root.innerHTML = html`
    <div class="viewer-page">
      <div class="viewer-stage" id="stage">
        <canvas class="viewer-canvas" id="canvas" aria-label="3D model viewport"></canvas>

        <div class="hud hud-stats" id="hud-stats" hidden></div>

        <div class="dropzone" id="dropzone">Drop a .glb file to view it</div>
        <div class="empty-state" id="empty-state">
          <div class="empty-state-icon">${iconSized("cube", "xl")}</div>
          <div class="empty-state-title">No model loaded</div>
          <div class="empty-state-sub">Open a DFF or drop a .glb here</div>
          <button class="btn btn-primary" id="empty-open">Open file</button>
          <div class="text-faint text-xs">&hellip; or press Ctrl+O</div>
        </div>

        <div class="viewer-toolbar glass" role="toolbar" aria-label="Viewer tools">
          <div class="toolbar-group" role="group" aria-label="Shading"></div>
          <div class="toolbar-group" role="group" aria-label="Overlays"></div>
          <div class="toolbar-group" role="group" aria-label="Camera"></div>
          <select class="select" id="light-preset" aria-label="Light preset">
            <option value="studio" selected>Studio</option>
            <option value="outdoor">Outdoor</option>
            <option value="top">Top</option>
          </select>
        </div>

        <div class="hud hud-gizmo" id="hud-gizmo" role="group" aria-label="Camera axes"></div>
        <div class="hud hud-scale" id="hud-scale" hidden></div>
      </div>

      <aside class="float-panel float-panel-left glass" aria-label="Parts">
        <div class="float-panel-header">
          ${iconMarkup("parts")}
          <span>Parts</span>
          <span class="spacer"></span>
          <button class="btn btn-ghost btn-icon" id="panel-parts-collapse" data-tip="Collapse ( [ )" aria-label="Collapse parts panel">${iconMarkup("panel-left")}</button>
        </div>
        <div class="float-panel-body">
          <input class="input tree-search" id="tree-search" type="search" placeholder="Filter parts…" aria-label="Filter parts" />
          <div id="tab-parts" class="part-tree" role="tree" aria-label="Part tree">
            <div class="empty">Load a model to see its parts</div>
          </div>
        </div>
      </aside>

      <aside class="float-panel float-panel-right glass" aria-label="Inspector">
        <div class="float-panel-header">
          ${iconMarkup("info")}
          <span>Inspector</span>
          <span class="spacer"></span>
          <button class="btn btn-ghost btn-icon" id="viewer-reset" data-tip="Discard this model and import another" aria-label="Reset project (discard model)">${iconMarkup("refresh")}</button>
          <button class="btn btn-ghost btn-icon" id="panel-inspector-collapse" data-tip="Collapse ( ] )" aria-label="Collapse inspector panel">${iconMarkup("panel-right")}</button>
        </div>
        <div class="side-tabs tabs">
          <button class="tab" data-tab="info" aria-selected="true">Info</button>
          <button class="tab" data-tab="paint" aria-selected="false">Paint</button>
          <button class="tab" data-tab="report" aria-selected="false">Report</button>
          <button class="tab" data-tab="convert" aria-selected="false">Convert</button>
        </div>
        <div class="float-panel-body">
          <div id="tab-info" class="info-panel">
            <div class="info-grid" id="info-grid"></div>
          </div>
          <div id="tab-paint" class="info-panel" hidden>
            <div class="paint-row">
              <label for="paint-primary">Primary paint</label>
              <input type="color" id="paint-primary" value="${DEFAULT_PAINTS.Primary}" />
            </div>
            <div class="paint-row">
              <label for="paint-secondary">Secondary paint</label>
              <input type="color" id="paint-secondary" value="${DEFAULT_PAINTS.Secondary}" />
            </div>
            <div class="paint-row">
              <label for="paint-dirt">Dirt level</label>
              <input type="range" id="paint-dirt" min="0" max="1" step="0.05" value="0" aria-label="Dirt level" />
            </div>
            <div class="paint-row paint-livery-row">
              <label>Paint skin (livery preview)</label>
              <div class="livery-status" id="livery-status">
                <span class="text-faint text-xs">No model loaded</span>
              </div>
            </div>
            <div class="paint-row paint-row-damage">
              <label>Damage preview</label>
              <div class="damage-status" id="damage-status">
                <span class="text-faint text-xs">No model loaded</span>
              </div>
            </div>
          </div>
          <div id="tab-report" class="info-panel" hidden>
            <div id="report-warnings"></div>
          </div>
          <div id="tab-convert" class="info-panel" hidden>
            <div id="convert-tab-body">
              <div class="convert-empty-mini text-faint text-xs">
                Import a model to convert it — drop a file or press Ctrl+O.
              </div>
            </div>
          </div>
        </div>
      </aside>
    </div>
  `;

  // Panel collapse (M20, keyboard [ and ]) — the panel elements are needed
  // early: the toolbar's Panels group and the header buttons share the state.
  const leftPanel = root.querySelector(".float-panel-left") as HTMLElement;
  const rightPanel = root.querySelector(".float-panel-right") as HTMLElement;
  const togglePanel = (panel: HTMLElement) => {
    // A hidden document freezes CSS transitions, so a panel that slides away
    // would stay put. When the window is in the background the end state is
    // applied without a transition.
    const hidden = document.hidden;
    if (hidden) panel.style.transition = "none";
    panel.classList.toggle("collapsed");
    if (hidden) {
      void panel.offsetHeight; // flush the new transform into the layout
      panel.style.transition = "";
    }
    viewer.invalidate();
  };

  // Panel toggle buttons and keyboard shortcuts.
  root.querySelector("#panel-parts-collapse")?.addEventListener("click", () => togglePanel(leftPanel));
  root.querySelector("#panel-inspector-collapse")?.addEventListener("click", () => togglePanel(rightPanel));
  document.addEventListener("keydown", (ev) => {
    if (ev.target instanceof HTMLInputElement) return;
    if (ev.key === "[") togglePanel(leftPanel);
    if (ev.key === "]") togglePanel(rightPanel);
  });

  // Toolbar groups (M8 stagger on load is implicit; groups are static).
  const shadingGroup = root.querySelector('.toolbar-group[aria-label="Shading"]') as HTMLElement;
  const overlayGroup = root.querySelector('.toolbar-group[aria-label="Overlays"]') as HTMLElement;
  const makeToolBtn = (def: ToolDef): HTMLElement => {
    const btn = document.createElement("button");
    btn.className = "tool-btn";
    btn.dataset.toggle = def.toggle;
    btn.dataset.tip = def.tip;
    btn.setAttribute("aria-pressed", String(!!def.defaultOn));
    btn.setAttribute("aria-label", def.tip);
    btn.innerHTML = iconMarkup(def.icon);
    return btn;
  };
  for (const def of SHADING_TOOLS) shadingGroup.append(makeToolBtn(def));
  for (const def of OVERLAY_TOOLS) overlayGroup.append(makeToolBtn(def));

  // Camera preset group.
  const cameraGroup = root.querySelector('.toolbar-group[aria-label="Camera"]') as HTMLElement;
  for (const preset of CAMERA_PRESETS) {
    const btn = document.createElement("button");
    btn.className = "tool-btn";
    btn.dataset.camera = preset.id;
    btn.dataset.tip = preset.tip;
    btn.setAttribute("aria-label", preset.tip);
    btn.innerHTML = iconMarkup(preset.icon);
    btn.addEventListener("click", () => {
      if (preset.id === "frame") viewer.frameModel();
      else viewer.setCameraPreset(preset.id);
    });
    cameraGroup.appendChild(btn);
  }

  // Panel toggles (4.3): toolbar buttons mirror the [ and ] shortcuts.
  const panelsGroup = document.createElement("div");
  panelsGroup.className = "toolbar-group";
  panelsGroup.setAttribute("role", "group");
  panelsGroup.setAttribute("aria-label", "Panels");
  const makePanelToggle = (panel: HTMLElement, tip: string, icon: IconName, key: string) => {
    const btn = document.createElement("button");
    btn.className = "tool-btn";
    btn.dataset.tip = `${tip} (${key})`;
    btn.setAttribute("aria-label", tip);
    btn.setAttribute("aria-pressed", String(!panel.classList.contains("collapsed")));
    btn.innerHTML = iconMarkup(icon);
    btn.addEventListener("click", () => {
      panel.classList.toggle("collapsed");
      btn.setAttribute("aria-pressed", String(!panel.classList.contains("collapsed")));
    });
    // Keep the pressed state in sync with the keyboard shortcut and the
    // panel header's collapse button.
    new MutationObserver(() => {
      btn.setAttribute("aria-pressed", String(!panel.classList.contains("collapsed")));
    }).observe(panel, { attributeFilter: ["class"] });
    return btn;
  };
  panelsGroup.append(
    makePanelToggle(leftPanel, "Parts panel", "panel-left", "["),
    makePanelToggle(rightPanel, "Inspector panel", "panel-right", "]"),
  );
  (root.querySelector(".viewer-toolbar") as HTMLElement).insertBefore(panelsGroup, root.querySelector("#light-preset"));

  // Axes gizmo (HUD): click an axis to snap the camera to it.
  const gizmo = root.querySelector("#hud-gizmo") as HTMLElement;
  gizmo.innerHTML = `<span class="gizmo-x">X</span><span class="gizmo-y">Y</span><span class="gizmo-z">Z</span>`;
  gizmo.addEventListener("click", (ev) => {
    const axis = (ev.target as HTMLElement).className.replace("gizmo-", "") as "x" | "y" | "z";
    if (!["x", "y", "z"].includes(axis)) return;
    const map = { x: "side", y: "top", z: "front" } as const;
    viewer.setCameraPreset(map[axis]);
  });

  const canvas = root.querySelector("#canvas") as HTMLCanvasElement;
  const fpsChip = document.querySelector("#status-fps") as HTMLElement | null;
  const fileStatus = document.querySelector("#status-file") as HTMLElement | null;

  // 7.2: faster auto-disable — p95 frame time over 60 frames above 20ms for 1s.
  const frameTimes: number[] = [];
  let slowSince = 0;
  let fastSince = 0;

  const viewer = new Viewer(canvas, {
    onStats: (fps) => {
      // The fps chip follows the Show-fps setting: off, auto (below 55), always.
      const mode = localStorage.getItem("vf-show-fps") ?? "off";
      const show = mode === "always" || (mode === "auto" && fps < 55);
      if (fpsChip) {
        fpsChip.hidden = !show;
        if (show) fpsChip.textContent = `${fps} fps`;
      }

      const glass = document.documentElement.dataset.glass ?? "auto";
      if (glass !== "auto") return;
      const frameMs = 1000 / Math.max(1, fps);
      frameTimes.push(frameMs);
      if (frameTimes.length > 60) frameTimes.shift();
      if (frameTimes.length === 60) {
        const sorted = [...frameTimes].sort((a, b) => a - b);
        const p95 = sorted[Math.floor(sorted.length * 0.95)];
        const now = performance.now();
        const disabled = document.documentElement.dataset.glassDisabled === "true";
        if (p95 > 20) {
          slowSince = slowSince || now;
          if (!disabled && now - slowSince > 1000) {
            document.documentElement.dataset.glassDisabled = "true";
          }
        } else if (p95 < 14) {
          fastSince = fastSince || now;
          if (disabled && now - fastSince > 5000) {
            delete document.documentElement.dataset.glassDisabled;
          }
        } else {
          slowSince = 0;
          fastSince = 0;
        }
      }
    },
    onError: (msg) => toast({ title: msg, kind: "error" }),
    onLoaded: (info) => renderInfo(info),
  });

  const ro = new ResizeObserver(() => viewer.resize());
  ro.observe(canvas.parentElement as HTMLElement);

  // M8 flow: the Convert tab lives in the inspector; a converted result
  // reloads straight into this viewer (no page switch).
  renderConvertTab(root, {
    onResultLoaded: (glbUrl, name) => void load(glbUrl, name),
  });

  // The page can be hidden (another tab is shown); the canvas loses its size
  // while hidden, so it must be resized again when the page comes back.
  document.addEventListener("vf:page-shown", (e) => {
    if ((e as CustomEvent<{ page: string }>).detail?.page !== "viewer") return;
    viewer.resize();
    viewer.invalidate();
  });

  // Expose the viewer for diagnostics and automated checks.
  (window as unknown as { vfViewer: Viewer }).vfViewer = viewer;

  // Toolbar toggles
  let toggles: ViewerToggles = { ...DEFAULT_TOGGLES };
  // Damage severity for the on-the-fly generator (user's choice).
  let damageSeverity = "medium";
  for (const btn of root.querySelectorAll<HTMLButtonElement>("[data-toggle]")) {
    btn.addEventListener("click", () => {
      const key = btn.dataset.toggle as keyof ViewerToggles;
      toggles = { ...toggles, [key]: !toggles[key] };
      btn.setAttribute("aria-pressed", String(toggles[key]));
      if (key === "bones") viewer.setBonesVisible(toggles.bones);
      else viewer.setToggles({ [key]: toggles[key] });

      // Keep the Paint tab's damage CTA label in sync (M8).
      if (key === "damaged") {
        const paintToggle = root.querySelector("#damage-toggle") as HTMLElement | null;
        if (paintToggle) {
          paintToggle.setAttribute("aria-pressed", String(toggles.damaged));
          paintToggle.innerHTML = `${iconMarkup("warn")} ${toggles.damaged ? "Show intact parts" : "Show damaged variants"}`;
        }
      }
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

  // M8 L6: dirt level preview (the in-game shader's dirtLevel, approximated).
  const dirtSlider = root.querySelector("#paint-dirt") as HTMLInputElement;
  dirtSlider.addEventListener("input", () => {
    viewer.applyDirt(Number(dirtSlider.value));
  });

  /** Generate the damage variants on the fly and reload the preview. */
  async function generateDamage(): Promise<void> {
    if (!currentSourcePath) {
      toast({ title: "The source path is unknown (re-import the model to generate damage).", kind: "error" });
      return;
    }

    const btn = root.querySelector("#damage-generate") as HTMLButtonElement | null;
    if (btn) {
      btn.disabled = true;
      btn.textContent = "Generating…";
    }

    const result = await bridge.generateDamage(currentSourcePath, damageSeverity);
    if (btn) {
      btn.disabled = false;
      btn.innerHTML = `${iconMarkup("warn")} Generate damage variants`;
    }

    if (!result.ok || !result.glbUrl) {
      toast({ title: result.error ?? "The damage generation failed", kind: "error" });
      return;
    }

    toast({ title: `${result.damagedPartCount ?? 0} damaged variant(s) generated`, kind: "ok" });
    // Load the damaged model; the damage status re-renders with the toggle on.
    await load(result.glbUrl, "damaged preview", currentSourcePath);
    renderDamageStatus();
    const toggle = root.querySelector("#damage-toggle") as HTMLButtonElement | null;
    if (toggle) {
      toggles = { ...toggles, damaged: true };
      viewer.setToggles({ damaged: true });
      toggle.setAttribute("aria-pressed", "true");
      toggle.innerHTML = `${iconMarkup("warn")} Show intact parts`;
    }
  }

  // Damage preview status + CTA (M8): the SA source defines `_dam` variants;
  // when present the toggle swaps them in; when absent (and a source is
  // known) the Generate CTA builds the damage variants on the fly and
  // reloads the preview.
  // Paint skin / livery preview (M8 L7): the paint-as-livery CTA in the Paint
  // tab. It shows whether the car's paint is baked (colour cannot change in
  // game) or tintable, and previews the neutralized base ON THE 3D MODEL —
  // the colour pickers above then tint it live, exactly like the game's
  // LSC repaint will.
  let liveryPreviewData: import("../bridge/bridge.js").BridgeLiveryPreview | null = null;
  let liveryAnalysis: import("../bridge/bridge.js").BridgeTuningAnalysis | null = null;
  let liveryMode: LiveryMode = "original";

  function renderLiveryStatus(): void {
    const box = root.querySelector("#livery-status") as HTMLElement | null;
    if (!box) return;

    const hasModel = !!viewer.getModel();
    if (!hasModel) {
      liveryPreviewData = null;
      liveryMode = "original";
      box.innerHTML = `<span class="text-faint text-xs">No model loaded</span>`;
      return;
    }

    if (!currentSourcePath) {
      box.innerHTML = `<span class="text-faint text-xs">The source path is unknown (re-import to preview the skin).</span>`;
      return;
    }

    if (liveryAnalysis && !liveryAnalysis.ok) {
      box.innerHTML = `<span class="text-faint text-xs">${liveryAnalysis.error ?? "The paint could not be analyzed."}</span>`;
      return;
    }

    const canMake = liveryAnalysis?.canMakeLiveries ?? false;
    const paintCount = liveryAnalysis?.paintMaterialCount ?? 0;
    const hasBaked = liveryAnalysis?.hasBakedPaint ?? false;

    if (liveryAnalysis === null) {
      box.innerHTML = `<span class="text-faint text-xs">analyzing the paint…</span>`;
      return;
    }

    if (paintCount === 0) {
      box.innerHTML = `<span class="text-faint text-xs">This model has no paint materials — the colour comes from the textures as they are.</span>`;
      return;
    }

    if (!hasBaked) {
      box.innerHTML = html`
        <div class="text-faint text-xs">The paint is already tintable — the colour pickers above work on this model as it is.</div>`;
      return;
    }

    box.innerHTML = html`
      <div class="text-faint text-xs">
        ${liveryMode === "original"
          ? "The paint is baked into the texture — the pickers above change nothing. Switch to the repaintable base to try colours:"
          : "The repaintable base is ON: pick a colour above and watch the model. This is what Los Santos Customs will do in-game."}
      </div>
      <div class="segmented" role="radiogroup" aria-label="Paint skin" id="livery-mode">
        <button class="segment" role="radio" data-value="original" aria-checked="${liveryMode === "original"}">Baked skin</button>
        <button class="segment" role="radio" data-value="neutral" aria-checked="${liveryMode === "neutral"}">Repaintable base</button>
      </div>
      ${!canMake ? "" : html`
        <div class="text-faint text-2xs">Conversion turns the baked skin into livery 1 and this base into livery 2 (the Convert tab controls it).</div>`}
    `;

    for (const seg of box.querySelectorAll<HTMLButtonElement>("#livery-mode .segment")) {
      seg.addEventListener("click", () => void setLiveryMode(seg.dataset.value as LiveryMode));
    }
  }

  /** Switches the 3D preview's paint skin (fetches the neutral map on first use). */
  async function setLiveryMode(mode: LiveryMode): Promise<void> {
    if (mode === liveryMode) return;

    if (mode === "neutral" && !liveryPreviewData) {
      const status = root.querySelector("#livery-status") as HTMLElement | null;
      if (status) status.innerHTML = `<span class="text-faint text-xs">loading the repaintable base…</span>`;
      liveryPreviewData = await bridge.getLiveryPreview(currentSourcePath);
      if (!liveryPreviewData.ok || !liveryPreviewData.neutralizedUrl) {
        liveryPreviewData = null;
        toast({ title: "The repaintable skin could not be generated.", kind: "error" });
        renderLiveryStatus();
        return;
      }
    }

    liveryMode = mode;
    viewer.applyLivery(
      mode,
      mode === "neutral" ? liveryPreviewData?.neutralizedUrl : undefined,
      liveryPreviewData?.textureName,
    );
    renderLiveryStatus();
  }

  /** Fetches the paint analysis when a source becomes known. */
  function armLiveryAnalysis(): void {
    liveryAnalysis = null;
    liveryPreviewData = null;
    liveryMode = "original";
    renderLiveryStatus();
    if (!currentSourcePath || !bridge.available) return;
    void bridge.analyzeTuning(currentSourcePath).then((analysis) => {
      liveryAnalysis = analysis;
      // A baked skin cannot be tinted in-game: the pickers must reflect that.
      // (Set once, here — not on every re-render, or the mode switch would be
      // undone by the re-render it triggers.)
      viewer.setPaintTintable(!(analysis.hasBakedPaint ?? false));
      renderLiveryStatus();
    }).catch(() => undefined);
  }

  function renderDamageStatus(): void {
    const box = root.querySelector("#damage-status") as HTMLElement | null;
    if (!box) return;

    // Count from the model's vfPartState extras (the same signal the viewer's
    // damage toggle swaps on) — not the part tree, whose name collection only
    // covers non-mesh nodes.
    const model = viewer.getModel();
    let damagedCount = 0;
    let hasModel = false;
    model?.traverse((obj) => {
      const state = (obj as { userData?: { vfPartState?: string } }).userData?.vfPartState;
      if (state) hasModel = true;
      if (state === "Damaged") damagedCount++;
    });

    if (!hasModel) {
      box.innerHTML = `<span class="text-faint text-xs">No model loaded</span>`;
      return;
    }

    if (damagedCount === 0) {
      // M8: generate the damage variants on the fly — either from the SA _dam
      // parts or synthesized (procedural crumple on the body panels) — then
      // reload the preview with the damaged state. The severity is the user's
      // choice: light / medium / heavy.
      box.innerHTML = html`
        <div class="text-faint text-xs">
          No damaged (${"_dam"}) part variants in this model.
        </div>
        ${currentSourcePath ? html`
          <div class="segmented" role="radiogroup" aria-label="Damage severity" id="damage-severity">
            <button class="segment" role="radio" data-value="light" aria-checked="false">Light</button>
            <button class="segment" role="radio" data-value="medium" aria-checked="true">Medium</button>
            <button class="segment" role="radio" data-value="heavy" aria-checked="false">Heavy</button>
          </div>
          <button class="btn btn-sm btn-primary" id="damage-generate">
            ${iconMarkup("warn")} Generate damage variants
          </button>
          <div class="text-faint text-2xs">Uses the SA _dam parts when present; otherwise synthesizes dented body panels and reloads the preview.</div>` : ""}
      `;

      for (const seg of box.querySelectorAll<HTMLButtonElement>("#damage-severity .segment")) {
        seg.addEventListener("click", () => {
          for (const s of box.querySelectorAll("#damage-severity .segment")) {
            s.setAttribute("aria-checked", String(s === seg));
          }
          damageSeverity = seg.dataset.value ?? "medium";
        });
      }

      const generate = box.querySelector("#damage-generate") as HTMLButtonElement | null;
      generate?.addEventListener("click", () => void generateDamage());
      return;
    }

    box.innerHTML = html`
      <button class="btn btn-sm" id="damage-toggle" aria-pressed="false">
        ${iconMarkup("warn")} Show damaged variants (${damagedCount})
      </button>
      ${currentSourcePath ? html`
        <div class="segmented" role="radiogroup" aria-label="Damage severity" id="damage-severity">
          <button class="segment" role="radio" data-value="light" aria-checked="${damageSeverity === "light"}">Light</button>
          <button class="segment" role="radio" data-value="medium" aria-checked="${damageSeverity === "medium"}">Medium</button>
          <button class="segment" role="radio" data-value="heavy" aria-checked="${damageSeverity === "heavy"}">Heavy</button>
        </div>
        <button class="btn btn-sm" id="damage-regen" data-tip="Regenerate the damage variants at this severity">${iconMarkup("refresh")} Regenerate</button>` : ""}
    `;
    const toggle = box.querySelector("#damage-toggle") as HTMLButtonElement | null;
    const regen = box.querySelector("#damage-regen") as HTMLButtonElement | null;
    regen?.addEventListener("click", () => void generateDamage());
    for (const seg of box.querySelectorAll<HTMLButtonElement>("#damage-severity .segment")) {
      seg.addEventListener("click", () => {
        for (const s of box.querySelectorAll("#damage-severity .segment")) {
          s.setAttribute("aria-checked", String(s === seg));
        }
        damageSeverity = seg.dataset.value ?? "medium";
      });
    }
    toggle?.addEventListener("click", () => {
      toggles = { ...toggles, damaged: !toggles.damaged };
      const pressed = toggles.damaged;
      toggle.setAttribute("aria-pressed", String(pressed));
      toggle.innerHTML = `${iconMarkup("warn")} ${pressed ? "Show intact parts" : `Show damaged variants (${damagedCount})`}`;
      viewer.setToggles({ damaged: pressed });
      // Keep the toolbar's Damaged button in sync.
      const toolbarBtn = root.querySelector("[data-toggle=damaged]") as HTMLElement | null;
      toolbarBtn?.setAttribute("aria-pressed", String(pressed));
    });
  }

  // Reset/discard (M8 flow): clear the model and return to the Import screen.
  root.querySelector("#viewer-reset")?.addEventListener("click", () => {
    viewer.clear();
    dirtSlider.value = "0";
    (root.querySelector("#empty-state") as HTMLElement).hidden = false;
    if (fileStatus) fileStatus.textContent = "";
    (root.querySelector("#hud-stats") as HTMLElement).hidden = true;
    (root.querySelector("#hud-scale") as HTMLElement).hidden = true;
    const info = root.querySelector("#info-grid") as HTMLElement;
    if (info) info.innerHTML = "";
    const tree = root.querySelector("#tab-parts") as HTMLElement;
    if (tree) tree.innerHTML = `<div class="empty">Load a model to see its parts</div>`;
    partRows = [];
    renderDamageStatus();
    const tab = root.querySelector("#convert-tab-body") as HTMLElement;
    if (tab) tab.innerHTML = `<div class="convert-empty-mini text-faint text-xs">Import a model to convert it — drop a file or press Ctrl+O.</div>`;
    renderLiveryStatus();
    armLiveryAnalysis();
    document.dispatchEvent(new CustomEvent("vf:navigate", { detail: "convert" }));
    toast({ title: "Model discarded", kind: "info" });
  });

  // Tabs
  for (const tab of root.querySelectorAll<HTMLButtonElement>(".tab")) {
    tab.addEventListener("click", () => {
      for (const t of root.querySelectorAll<HTMLButtonElement>(".tab")) {
        t.setAttribute("aria-selected", String(t === tab));
      }
      (root.querySelector("#tab-info") as HTMLElement).hidden = tab.dataset.tab !== "info";
      (root.querySelector("#tab-paint") as HTMLElement).hidden = tab.dataset.tab !== "paint";
      (root.querySelector("#tab-report") as HTMLElement).hidden = tab.dataset.tab !== "report";
      (root.querySelector("#tab-convert") as HTMLElement).hidden = tab.dataset.tab !== "convert";
    });
  }

  // Part tree state
  let partRows: PartRowState[] = [];
  let treeFilter = "";

  const treeSearch = root.querySelector("#tree-search") as HTMLInputElement;
  treeSearch.addEventListener("input", () => {
    treeFilter = treeSearch.value.trim().toLowerCase();
    renderPartTree();
  });

  // Opening files
  let currentSourcePath = "";
  const openViaBridge = async (): Promise<void> => {
    if (!bridge.available) return;
    try {
      const res = await bridge.openFile();
      if (res.ok && res.glbUrl) {
        await load(res.glbUrl, res.fileName ?? "model", res.sourcePath);
        if (res.reportWarnings) showWarnings(res.reportWarnings);
      } else if (res.error) {
        toast({ title: res.error, kind: "error" });
      }
    } catch (err) {
      toast({ title: err instanceof Error ? err.message : String(err), kind: "error" });
    }
  };

  async function load(url: string, name: string, sourcePath?: string): Promise<void> {
    void bridge.log(`load ${name} from ${url}`);
    (root.querySelector("#empty-state") as HTMLElement).hidden = true;
    if (fileStatus) fileStatus.textContent = name;
    currentSourcePath = sourcePath ?? "";
    try {
      await viewer.loadGlb(url);
      void bridge.log(`loaded ${name}`);
      // M8 flow: the imported model arms the Convert tab (by its real path
      // when the host knows it — drop, dialog, or staged result).
      if (sourcePath) {
        const handle = (root as HTMLElement & { vfConvertTab?: { armFor(path: string): void } }).vfConvertTab;
        handle?.armFor(sourcePath);
      }

      // M8 L7: the paint skin analysis follows the load (the Paint tab's CTA).
      renderLiveryStatus();
      if (sourcePath) {
        armLiveryAnalysis();
      }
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
      else if (r.error) toast({ title: r.error, kind: "error" });
    });
  });

  /** Fallback: send the file bytes to the host (used when no path is available). */
  async function sendBytes(file: File): Promise<void> {
    try {
      const base64 = await fileToBase64(file);
      const res = await bridge.openDroppedFile(file.name, base64);
      if (res.ok && res.glbUrl) {
        void load(res.glbUrl, res.fileName ?? file.name, res.sourcePath);
        if (res.reportWarnings?.length) showWarnings(res.reportWarnings);
      } else if (res.error) {
        toast({ title: res.error, kind: "error" });
      }
    } catch (err) {
      toast({ title: String(err), kind: "error" });
    }
  }
  document.addEventListener("vf:open-path", (e) => {
    const detail = (e as unknown as CustomEvent<{ path: string; url?: string }>).detail;
    if (detail?.url) void load(detail.url, detail.path.split(/[\\/]/).pop() ?? "model", detail.path);
  });

  // The host pushes a model after an OS drag-and-drop or a --open argument.
  onHostEvent((event) => {
    void bridge.log(`host event modelLoaded: ok=${event.result?.ok} url=${event.result?.glbUrl ?? "-"}`);
    const result = event.result;
    if (result.ok && result.glbUrl) {
      void load(result.glbUrl, result.fileName ?? "model", result.sourcePath);
      if (result.reportWarnings?.length) {
        showWarnings(result.reportWarnings);
      }
    } else if (result.error) {
      toast({ title: result.error, kind: "error" });
    }
  });

  function showWarnings(warnings: { level: string; code: string; message: string }[]): void {
    const box = root.querySelector("#report-warnings") as HTMLElement;
    box.innerHTML = "";
    if (warnings.length === 0) {
      box.innerHTML = `<div class="check-line status status-ok">${iconSized("check", "sm")}<span>No warnings</span></div>`;
      return;
    }
    for (const w of warnings) {
      const row = document.createElement("div");
      row.className = "report-row";
      row.innerHTML = `${levelIcon(w.level)}<span class="report-code">${escapeHtml(w.code)}</span>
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

    // HUD stats chip (tris, parts, textures).
    const hud = root.querySelector("#hud-stats") as HTMLElement;
    hud.hidden = false;
    hud.innerHTML = `<span class="chip">${info.triangles.toLocaleString()} tris</span>
      <span class="chip">${info.nodes.toLocaleString()} parts</span>
      <span class="chip">${info.textures.toLocaleString()} textures</span>`;

    // Scale bar (HUD): the model size in metres.
    const scale = root.querySelector("#hud-scale") as HTMLElement;
    const size = viewer.getModelSize();
    if (size) {
      scale.hidden = false;
      const longest = Math.max(size.x, size.y, size.z);
      scale.innerHTML = `<span class="scale-bar"></span><span class="text-faint">${longest.toFixed(2)} m</span>`;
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

    if (treeFilter) {
      partRows = partRows.filter((r) => r.name.toLowerCase().includes(treeFilter));
    }

    if (partRows.length === 0) {
      treeEl.innerHTML = `<div class="empty">No parts</div>`;
      renderDamageStatus();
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

    const makeTreeRow = (row: (typeof partRows)[number], indent: boolean): HTMLElement => {
      const el = document.createElement("div");
      el.className = "tree-row" + (indent ? " tree-row-child" : "") + (row.damaged ? " damaged" : "");
      el.setAttribute("role", "treeitem");
      el.tabIndex = 0;
      const badge = row.damaged ? `<span class="tree-badge">dam</span>` : "";
      el.innerHTML = `<span class="tree-name">${escapeHtml(row.name)}${badge}</span>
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
      return el;
    };

    // Keyboard navigation: ArrowUp/ArrowDown move between visible tree rows.
    treeEl.addEventListener("keydown", (e) => {
      if (e.key !== "ArrowDown" && e.key !== "ArrowUp") return;
      e.preventDefault();
      const rows = Array.from(treeEl.querySelectorAll<HTMLElement>(".tree-row"));
      const idx = rows.indexOf(document.activeElement as HTMLElement);
      const next = e.key === "ArrowDown" ? Math.min(rows.length - 1, idx + 1) : Math.max(0, idx - 1);
      rows[next]?.focus();
    });

    for (const label of tagOrder) {
      const group = byTag.get(label)!;
      const groupEl = document.createElement("div");
      groupEl.className = "tree-group";

      const header = document.createElement("button");
      header.className = "tree-group-header";
      header.setAttribute("aria-expanded", "true");
      header.innerHTML = `${iconSized("caret", "sm")}
        <span>${escapeHtml(label)}</span>
        <span class="tree-count">${group.items.reduce((acc, [, rows]) => acc + rows.length, 0)}</span>`;
      const body = document.createElement("div");
      body.className = "tree-group-body";
      header.addEventListener("click", () => {
        const open = header.getAttribute("aria-expanded") === "true";
        header.setAttribute("aria-expanded", String(!open));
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
        famHeader.innerHTML = `${iconSized("caret", "sm")}
          <span class="tree-name">${escapeHtml(base)}</span>
          <span class="tree-count">${rows.length}</span>`;
        const famBody = document.createElement("div");
        famBody.className = "tree-family-body";
        famHeader.addEventListener("click", () => {
          const open = famHeader.getAttribute("aria-expanded") === "true";
          famHeader.setAttribute("aria-expanded", String(!open));
        });
        family.append(famHeader, famBody);
        for (const row of rows) {
          famBody.appendChild(makeTreeRow(row, true));
        }
        body.appendChild(family);
      }

      treeEl.appendChild(groupEl);
    }

    // M8: stagger-in the groups.
    stagger([...treeEl.querySelectorAll(".tree-group")], 20, 12);
    renderDamageStatus();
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

function levelIcon(level: string): string {
  if (level === "Error") return iconSized("error", "sm");
  if (level === "Warning") return iconSized("warn", "sm");
  return iconSized("check", "sm");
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

function escapeHtml(s: string): string {
  return s.replace(/[&<>"']/g, (c) =>
    ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[c] ?? c,
  );
}
