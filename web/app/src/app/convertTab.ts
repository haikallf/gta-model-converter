import { bridge, onConvertProgress, type BridgeDetectResult, type BridgeConvertResult, type BridgeConvertStep, type BridgeReadinessCheck } from "../bridge/bridge.js";
import { iconMarkup, iconSized, type IconName } from "../icons/icons.js";
import { toast } from "../ui/overlay.js";

const html = String.raw;

function escapeHtml(s: string): string {
  return s.replace(/[&<>"']/g, (c) => `&#${c.charCodeAt(0)};`);
}

/** The vehicle classes the game resolves for add-on cars (must match AddonOptions.VehicleClasses). */
const VEHICLE_CLASSES = [
  "VC_COMPACT", "VC_SEDAN", "VC_SUV", "VC_COUPE", "VC_MUSCLE", "VC_SPORT_CLASSIC",
  "VC_SPORT", "VC_SUPER", "VC_MOTORCYCLE", "VC_OFF_ROAD", "VC_VAN", "VC_CYCLE",
  "VC_BOAT", "VC_UTILITY", "VC_SERVICE", "VC_EMERGENCY", "VC_MILITARY",
  "VC_COMMERCIAL", "VC_TRAIN", "VC_OPEN_WHEEL",
];

interface TargetOption {
  id: string;
  label: string;
  description: string;
  needsName: boolean;
  requireNewName?: boolean;
  /** The add-on target exposes identity/handling customization. */
  isAddon?: boolean;
}

const SA_TARGETS: TargetOption[] = [
  { id: "enhanced-addon", label: "GTA V Enhanced — add-on", description: "A dlc.rpf add-on pack for the onigiri loader; spawns as a NEW vehicle.", needsName: true, requireNewName: true, isAddon: true },
  { id: "legacy", label: "GTA V Legacy", description: "A .yft/.ytd pair for GTA V Legacy.", needsName: false },
  { id: "preview", label: "Nothing (already viewing)", description: "Stay in the viewer; nothing is written.", needsName: false },
];

const LEGACY_TARGETS: TargetOption[] = [
  { id: "enhanced-replace", label: "GTA V Enhanced — replace", description: "A Gen9 .yft/.ytd for GTA V Enhanced.", needsName: false },
  { id: "preview", label: "Nothing (already viewing)", description: "Stay in the viewer; nothing is written.", needsName: false },
];

const ENHANCED_TARGETS: TargetOption[] = [
  { id: "preview", label: "Nothing (already viewing)", description: "Enhanced is the native target; inspect it here.", needsName: false },
];

/**
 * The Convert tab in the viewer inspector (M8 flow rework): the user imports a
 * model, sees it in 3D, reads the readiness checkup, and only then converts.
 * Rendered into #tab-convert of the viewer page.
 */
export function renderConvertTab(
  root: HTMLElement,
  hooks: {
    onResultLoaded: (glbUrl: string, name: string) => void;
  },
): void {
  const body = root.querySelector("#convert-tab-body") as HTMLElement;
  let sourcePath = "";
  let detected: BridgeDetectResult | null = null;
  let selectedTarget = "";
  let nameEdited = false;
  let checks: BridgeReadinessCheck[] = [];
  let outDir = "";
  let converting = false;

  // Add-on options (M8 flow: user-customizable identity). Empty string means
  // "not set" — the host falls back to a derived default.
  let gameName = "";
  let makeName = "";
  let vehicleClass = "VC_UTILITY";
  let handlingMode: "stock" | "sa" = "stock";
  let handlingPreview: import("../bridge/bridge.js").BridgeHandlingPreview | null = null;

  /** Arm the tab after a model was imported (path is known). */
  function armFor(path: string): void {
    sourcePath = path;
    detected = null;
    checks = [];
    selectedTarget = "";
    nameEdited = false;
    gameName = "";
    makeName = "";
    vehicleClass = "VC_UTILITY";
    handlingMode = "stock";
    handlingPreview = null;
    void detect();
  }

  async function detect(): Promise<void> {
    if (!sourcePath) return;
    const result = await bridge.detectSource(sourcePath);
    detected = result;
    if (bridge.available) {
      void bridge.getSettings().then((s) => {
        if (!outDir) outDir = s.outputPath ?? "";
        render();
      }).catch(() => undefined);
    }

    await refreshChecks();
  }

  async function refreshChecks(): Promise<void> {
    if (!sourcePath) return;
    checks = await bridge.checkReadiness(sourcePath, selectedTarget || undefined);
    render();
  }

  function targetsFor(): TargetOption[] {
    if (!detected?.ok) return [];
    return detected.format === "sa" ? SA_TARGETS
      : detected.format === "legacy" ? LEGACY_TARGETS
      : ENHANCED_TARGETS;
  }

  function blockingCount(): number {
    // The optional Enhanced-install check never blocks.
    return checks.filter((c) => !c.ok && c.id !== "enhanced").length;
  }

  function defaultGameName(): string {
    const base = nameValue().trim();
    return base ? base.charAt(0).toUpperCase() + base.slice(1) : "";
  }

  /** The SA handling stats, rendered read-only when "From SA handling" is on. */
  function renderHandlingPreview(): string {
    if (!handlingPreview || !handlingPreview.ok) {
      return `<span class="text-faint">${escapeHtml(handlingPreview?.error ?? "No SA handling entry found; the stock handling is used.")}</span>`;
    }

    const h = handlingPreview;
    return html`
      <div class="check-line status status-ok">${iconMarkup("check")}<span>SA entry: ${escapeHtml(h.sourceVehicle ?? "")}</span></div>
      <div class="hp-grid mono text-2xs">
        <span>mass</span><span>${h.mass ?? "-"} kg</span>
        <span>gears</span><span>${h.numberOfGears ?? "-"}</span>
        <span>top speed</span><span>${h.maxVelocityKmh ?? "-"} km/h</span>
        <span>accel</span><span>${h.engineAcceleration ?? "-"}</span>
        <span>drive</span><span>${(h.driveType ?? "-") === "F" ? "FWD" : (h.driveType ?? "-") === "R" ? "RWD" : (h.driveType ?? "-") === "4" ? "AWD" : h.driveType ?? "-"}</span>
        <span>brakes</span><span>${h.brakeDeceleration ?? "-"}</span>
        <span>steering</span><span>${h.steeringLock ?? "-"}°</span>
        <span>traction</span><span>${h.tractionMultiplier ?? "-"}</span>
      </div>`;
  }

  function render(): void {
    if (!sourcePath || !detected) {
      body.innerHTML = html`
        <div class="convert-empty-mini text-faint text-xs">
          Import a model to convert it — drop a file or press Ctrl+O.
        </div>`;
      return;
    }

    if (!detected.ok) {
      body.innerHTML = html`
        <div class="check-line status status-blocked">${iconMarkup("error")}<span>${escapeHtml(detected.error ?? "Could not read this file.")}</span></div>`;
      return;
    }

    const targets = targetsFor();
    if (!selectedTarget && targets.length > 0) {
      selectedTarget = targets[0].id;
    }
    const target = targets.find((t) => t.id === selectedTarget);
    const problems = nameProblems();

    body.innerHTML = html`
      <div class="detect-chip">
        <span class="chip chip-ok">${escapeHtml(detected.formatLabel ?? detected.format ?? "")}</span>
      </div>
      <div class="text-faint text-xs">${escapeHtml(detected.vehicleName ?? "")} ·
        ${detected.partCount ?? 0} parts · ${detected.textureCount ?? 0} textures</div>

      <span class="field-label">Ready to convert</span>
      <div class="checkup-list" id="checkup-list">
        ${checks.map((c) => html`
          <div class="check-line status ${c.ok ? "status-ok" : c.id === "enhanced" ? "status-warn" : "status-blocked"}">
            ${iconMarkup(c.ok ? "check" : "warn")}
            <span class="check-label">${escapeHtml(c.label)}</span>
          </div>
          ${c.detail ? `<div class="check-detail mono text-2xs">${escapeHtml(c.detail)}</div>` : ""}
          ${!c.ok && c.fixHint ? `<div class="check-detail text-2xs">${escapeHtml(c.fixHint)}</div>` : ""}
        `).join("")}
      </div>

      <span class="field-label">Convert to</span>
      <div class="target-list" id="tab-target-list" role="radiogroup" aria-label="Conversion target">
        ${targets.map((t, i) => html`
          <label class="target-option">
            <input type="radio" name="tab-convert-target" value="${t.id}" ${t.id === selectedTarget || (!selectedTarget && i === 0) ? "checked" : ""} />
            <span class="target-label">${t.label}</span>
            <span class="target-desc text-faint text-xs">${t.description}</span>
          </label>
        `).join("")}
      </div>

      ${target?.needsName ? html`
        <div class="field">
          <span class="field-label">Spawn name (model name)</span>
          <input class="input mono" id="tab-convert-name" type="text" spellcheck="false" value="${escapeHtml(nameValue())}" />
          <div class="field-error text-xs" id="tab-name-error" ${problems.length ? "" : "hidden"}>${escapeHtml(problems.join(" "))}</div>
        </div>` : ""}

      ${target?.isAddon ? html`
        <span class="field-label">Add-on details</span>
        <div class="field">
          <span class="field-label">Display name</span>
          <input class="input" id="tab-game-name" type="text" spellcheck="false" value="${escapeHtml(gameName || defaultGameName())}" placeholder="Shown in-game" />
        </div>
        <div class="field">
          <span class="field-label">Manufacturer</span>
          <input class="input" id="tab-make-name" type="text" spellcheck="false" value="${escapeHtml(makeName || defaultGameName())}" placeholder="e.g. VAPID" />
        </div>
        <div class="field">
          <span class="field-label">Category</span>
          <select class="select" id="tab-vehicle-class" aria-label="Vehicle category">
            ${VEHICLE_CLASSES.map((c) => `<option value="${c}" ${c === vehicleClass ? "selected" : ""}>${c.replace("VC_", "").replace(/_/g, " ").toLowerCase()}</option>`).join("")}
          </select>
        </div>
        <div class="field">
          <span class="field-label">Handling &amp; performance</span>
          <div class="segmented" role="radiogroup" aria-label="Handling source" id="tab-handling-mode">
            <button class="segment" role="radio" data-value="stock" aria-checked="${handlingMode === "stock"}">Stock (template)</button>
            <button class="segment" role="radio" data-value="sa" aria-checked="${handlingMode === "sa"}">From SA handling</button>
          </div>
          <div class="handling-preview text-xs" id="tab-handling-preview">
            ${handlingMode === "sa" ? renderHandlingPreview() : `<span class="text-faint">Reuses the template vehicle's game-proven handling (sultan).</span>`}
          </div>
        </div>` : ""}

      <div class="field">
        <span class="field-label">Output folder</span>
        <div class="row">
          <input class="input mono text-xs" id="tab-convert-out" type="text" spellcheck="false" value="${escapeHtml(outDir)}" />
          <button class="btn" id="tab-convert-out-pick" data-tip="Choose folder">${iconMarkup("folder")}</button>
        </div>
      </div>

      <button class="btn btn-primary btn-lg btn-block ${blockingCount() > 0 || problems.length ? "is-disabled" : ""}" id="tab-convert-run">
        ${blockingCount() > 0 ? "Fix the issues above first" : `Convert ${"\u2192"}`}
      </button>
    `;

    wire();
  }

  function nameValue(): string {
    const input = body.querySelector("#tab-convert-name") as HTMLInputElement | null;
    if (input && nameEdited) return input.value;
    const base = (detected?.vehicleName ?? "vehicle").toLowerCase().replace(/[^a-z0-9_]/g, "");
    return `vf_${base}`.slice(0, 20);
  }

  function nameProblems(): string[] {
    const target = targetsFor().find((t) => t.id === selectedTarget);
    if (!target?.needsName) return [];
    const name = nameValue().trim();
    const problems: string[] = [];
    if (!name) problems.push("The name is empty.");
    if (name.length > 20) problems.push(`The name is ${name.length} characters; the limit is 20.`);
    if (name && !/^[a-zA-Z]/.test(name)) problems.push("The name must start with a letter.");
    if (name && /[^a-zA-Z0-9_]/.test(name)) problems.push("Letters, digits and underscore only.");
    if (target.requireNewName && detected?.vehicleName &&
        name.toLowerCase() === detected.vehicleName.toLowerCase()) {
      problems.push(`'${name}' is the source name; an add-on needs a NEW name.`);
    }
    return problems;
  }

  function wire(): void {
    for (const radio of body.querySelectorAll<HTMLInputElement>("input[type=radio]")) {
      radio.addEventListener("change", async () => {
        selectedTarget = radio.value;
        nameEdited = false;
        await refreshChecks();
      });
    }

    const nameInput = body.querySelector("#tab-convert-name") as HTMLInputElement | null;
    nameInput?.addEventListener("input", () => {
      nameEdited = true;
      const problems = nameProblems();
      const err = body.querySelector("#tab-name-error") as HTMLElement | null;
      if (err) {
        err.textContent = problems.join(" ");
        err.hidden = problems.length === 0;
      }
      const run = body.querySelector("#tab-convert-run") as HTMLElement | null;
      if (run) {
        run.classList.toggle("is-disabled", problems.length > 0 || blockingCount() > 0);
        run.textContent = problems.length > 0 ? "Fix the name first" : blockingCount() > 0 ? "Fix the issues above first" : "Convert \u2192";
      }
    });

    // Add-on details (M8 flow): identity fields the user customizes.
    const gameNameInput = body.querySelector("#tab-game-name") as HTMLInputElement | null;
    gameNameInput?.addEventListener("input", () => {
      gameName = gameNameInput.value.trim();
    });

    const makeNameInput = body.querySelector("#tab-make-name") as HTMLInputElement | null;
    makeNameInput?.addEventListener("input", () => {
      makeName = makeNameInput.value.trim();
    });

    const classSelect = body.querySelector("#tab-vehicle-class") as HTMLSelectElement | null;
    classSelect?.addEventListener("change", () => {
      vehicleClass = classSelect.value;
    });

    // Handling source: stock vs the SA entry (with a live performance preview).
    for (const seg of body.querySelectorAll<HTMLButtonElement>("#tab-handling-mode .segment")) {
      seg.addEventListener("click", async () => {
        handlingMode = seg.dataset.value as "stock" | "sa";
        if (handlingMode === "sa" && !handlingPreview && detected?.vehicleName) {
          handlingPreview = await bridge.getHandlingPreview(detected.vehicleName);
        }

        for (const s of body.querySelectorAll("#tab-handling-mode .segment")) {
          s.setAttribute("aria-checked", String(s === seg));
        }

        const preview = body.querySelector("#tab-handling-preview") as HTMLElement | null;
        if (preview) {
          preview.innerHTML = handlingMode === "sa" ? renderHandlingPreview() : `<span class="text-faint">Reuses the template vehicle's game-proven handling (sultan).</span>`;
        }
      });
    }

    const outInput = body.querySelector("#tab-convert-out") as HTMLInputElement | null;
    outInput?.addEventListener("input", () => {
      outDir = outInput.value.trim();
    });

    body.querySelector("#tab-convert-out-pick")?.addEventListener("click", async () => {
      if (!bridge.available) return;
      const dir = await bridge.pickDirectory();
      if (dir) {
        outDir = dir;
        const input = body.querySelector("#tab-convert-out") as HTMLInputElement | null;
        if (input) input.value = dir;
      }
    });

    body.querySelector("#tab-convert-run")?.addEventListener("click", () => void run());
  }

  async function run(): Promise<void> {
    if (converting) return;
    if (blockingCount() > 0) {
      toast({ title: "Fix the blocking issues first", kind: "error" });
      return;
    }

    const problems = nameProblems();
    if (problems.length > 0) {
      toast({ title: problems[0], kind: "error" });
      return;
    }

    const target = targetsFor().find((t) => t.id === selectedTarget);
    if (!target || target.id === "preview") return;

    converting = true;
    renderProgress();
    try {
      const result = await bridge.convert({
        inputPath: sourcePath,
        target: selectedTarget,
        modelName: target.needsName ? nameValue().trim() : undefined,
        outputDir: outDir || undefined,
        profile: detected?.templateProfile ?? undefined,
        gameName: target.isAddon ? gameName || undefined : undefined,
        makeName: target.isAddon ? makeName || undefined : undefined,
        vehicleClass: target.isAddon ? vehicleClass : undefined,
        handlingMode: target.isAddon ? handlingMode : undefined,
      });
      converting = false;
      if (result.ok) {
        await showResult(result);
      } else {
        render();
        toast({ title: result.error ?? "The conversion failed", kind: "error" });
        for (const e of (result.errors ?? []).slice(0, 2)) {
          toast({ title: e.message, kind: "error" });
        }
      }
    } catch (err) {
      converting = false;
      render();
      toast({ title: String(err), kind: "error" });
    }
  }

  function renderProgress(): void {
    body.innerHTML = html`
      <div class="convert-progress-mini">
        <div class="convert-progress-title">Converting…</div>
        <div class="progress-track"><div class="progress-fill" id="tab-progress-fill"></div></div>
        <ol class="step-list" id="tab-step-list"></ol>
      </div>
    `;
  }

  onConvertProgress((event) => {
    const fill = body.querySelector("#tab-progress-fill") as HTMLElement | null;
    if (fill) fill.style.width = `${event.total > 0 ? Math.round((event.done / event.total) * 100) : 0}%`;
    const list = body.querySelector("#tab-step-list") as HTMLElement | null;
    if (list) {
      const li = document.createElement("li");
      li.className = "step-item";
      li.innerHTML = `<span class="step-check">${iconMarkup("check")}</span><span>${escapeHtml(event.step.label)}</span>`;
      list.appendChild(li);
    }
  });

  async function showResult(result: BridgeConvertResult): Promise<void> {
    const files = result.outputFiles ?? [];

    // Stage the converted model into the viewer so the user sees the result
    // immediately (same pipeline as importing).
    let staged = false;
    if (result.yftPath) {
      const open = await bridge.stageGlb(result.yftPath);
      if (open.ok && open.glbUrl) {
        hooks.onResultLoaded(open.glbUrl, result.modelName ?? "result");
        staged = true;
      }
    }

    body.innerHTML = html`
      <div class="result-mini">
        <div class="result-head">
          ${iconSized("check-draw", "md")}
          <div>
            <div class="result-title">Conversion complete</div>
            <div class="text-faint text-xs">${escapeHtml(result.qualitySummary ?? "")}</div>
          </div>
        </div>
        ${files.length ? html`
          <ul class="file-list mono text-2xs">
            ${files.slice(0, 12).map((f) => `<li>${escapeHtml(f)}</li>`).join("")}
          </ul>` : ""}
        ${result.warnings?.length ? html`
          <div class="result-warnings">
            ${result.warnings.slice(0, 3).map((w) => `<div class="text-xs">${escapeHtml(w.message)}</div>`).join("")}
          </div>` : ""}
        ${result.installTxtPath ? html`
          <span class="field-label">Install steps</span>
          <ol class="install-steps" id="tab-install-steps">
            <li class="text-faint text-xs">loading…</li>
          </ol>` : ""}
        ${result.yftPath ? html`
          <span class="field-label">Generated maps</span>
          <div class="map-grid" id="tab-generated-maps">
            <span class="text-faint text-xs">loading…</span>
          </div>` : ""}
        <div class="result-actions">
          <button class="btn" id="tab-result-open-folder">${iconMarkup("folder")} Open folder</button>
          <button class="btn" id="tab-result-again">Convert again</button>
        </div>
        ${staged ? "" : `<div class="text-faint text-xs">The model is displayed in the viewer.</div>`}
      </div>
    `;

    body.querySelector("#tab-result-open-folder")?.addEventListener("click", () => {
      if (result.outputDir) void bridge.openFolder(result.outputDir);
    });

    body.querySelector("#tab-result-again")?.addEventListener("click", () => {
      void armFor(sourcePath);
    });

    const installSteps = body.querySelector("#tab-install-steps") as HTMLElement | null;
    if (installSteps && result.installTxtPath) {
      void bridge.getInstallGuide(result.installTxtPath).then((text) => {
        if (!text) {
          installSteps.innerHTML = `<li class="text-faint text-xs">Open INSTALL.txt in the output folder.</li>`;
          return;
        }

        const lines = text.split(/\r?\n/).map((l) => l.trim())
          .filter((l) => l.length > 0 && !l.startsWith("#") && !l.startsWith("="));
        installSteps.innerHTML = lines.map((l) => {
          const isPath = /^[\w]:\\/.test(l) || l.includes("\\dlcpacks\\");
          return `<li class="${isPath ? "mono text-2xs" : "text-xs"}">${escapeHtml(l)}</li>`;
        }).join("");
      });
    }

    const mapGrid = body.querySelector("#tab-generated-maps") as HTMLElement | null;
    if (mapGrid && result.yftPath) {
      void bridge.getGeneratedMaps(result.yftPath).then((maps) => {
        if (maps.length === 0) {
          mapGrid.innerHTML = `<span class="text-faint text-xs">No maps were generated.</span>`;
          return;
        }

        mapGrid.innerHTML = maps.map((m) => html`
          <figure class="map-thumb">
            <img src="${m.dataUrl}" alt="${escapeHtml(m.name)}" width="56" height="56" />
            <figcaption class="text-2xs"><span class="map-role">${escapeHtml(m.role)}</span></figcaption>
          </figure>
        `).join("");
      });
    }
  }

  // Initial state.
  render();

  // Public-ish handle for the viewer page.
  (root as HTMLElement & { vfConvertTab?: { armFor(path: string): void } }).vfConvertTab = { armFor };
}
