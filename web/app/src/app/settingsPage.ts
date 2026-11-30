import { bridge, type BridgeCheckResult, type BridgeSettings } from "../bridge/bridge.js";
import { iconSized, iconMarkup, type IconName } from "../icons/icons.js";
import { toast, listShortcuts } from "../ui/overlay.js";
import { appearance, type AppearanceState } from "../state/state.js";

const html = String.raw;

export interface SettingsState {
  settings?: BridgeSettings;
}

export interface AppShellState {
  settings?: BridgeSettings;
}

interface SettingKey {
  key: PathKey;
  label: string;
  hint: string;
  checkCode: string;
}

/** Only the path-valued settings are edited as text fields. */
type PathKey = "codeWalkerPath" | "legacyPath" | "enhancedPath" | "saPath" | "inputPath" | "outputPath";

const KEYS: SettingKey[] = [
  { key: "codeWalkerPath", label: "CodeWalker folder", hint: "Local copy; not bundled for licence reasons.", checkCode: "P1" },
  { key: "legacyPath", label: "GTA V Legacy", hint: "Stock templates and replace/addon paths.", checkCode: "P2" },
  { key: "enhancedPath", label: "GTA V Enhanced", hint: "Game testing and Enhanced output.", checkCode: "P3" },
  { key: "saPath", label: "GTA San Andreas", hint: "Reference data and stock model comparison.", checkCode: "P4" },
  { key: "inputPath", label: "Input models folder", hint: "Batch conversion source.", checkCode: "P5" },
  { key: "outputPath", label: "Output folder", hint: "All generated files.", checkCode: "P6" },
];

const SECTIONS: { id: string; label: string; icon: IconName }[] = [
  { id: "paths", label: "Paths", icon: "folder" },
  { id: "appearance", label: "Appearance", icon: "palette" },
  { id: "motion", label: "Motion & performance", icon: "zap" },
  { id: "shortcuts", label: "Shortcuts", icon: "keyboard" },
  { id: "doctor", label: "Doctor", icon: "check" },
  { id: "about", label: "About", icon: "info" },
];

const ACCENTS: { id: AppearanceState["accent"]; label: string }[] = [
  { id: "indigo", label: "Indigo" },
  { id: "violet", label: "Violet" },
  { id: "cyan", label: "Cyan" },
  { id: "teal", label: "Teal" },
  { id: "amber", label: "Amber" },
  { id: "rose", label: "Rose" },
  { id: "mono", label: "Mono" },
];

export function renderSettingsPage(root: HTMLElement, state: SettingsState): void {
  root.innerHTML = html`
    <div class="settings-page">
      <nav class="settings-nav" aria-label="Settings sections" id="settings-nav"></nav>
      <div class="settings-content scroll" id="settings-content">
        <h1 class="settings-page-title">Settings</h1>

        <section class="settings-section" id="sec-paths" aria-labelledby="sec-paths-title">
          <h2 class="settings-section-title" id="sec-paths-title">Paths</h2>
          <div class="settings-section" id="settings-section"></div>
          <div class="row">
            <button class="btn" id="settings-detect">Auto-detect paths</button>
          </div>
        </section>

        <section class="settings-section" id="sec-appearance" aria-labelledby="sec-appearance-title">
          <h2 class="settings-section-title" id="sec-appearance-title">Appearance</h2>
          <div class="settings-card">
            <span class="field-label">Theme</span>
            <div class="segmented" role="radiogroup" aria-label="Theme" id="settings-theme">
              <button class="segment" role="radio" data-value="system" aria-checked="false">System</button>
              <button class="segment" role="radio" data-value="dark" aria-checked="false">Dark</button>
              <button class="segment" role="radio" data-value="light" aria-checked="false">Light</button>
            </div>
          </div>
          <div class="settings-card">
            <span class="field-label">Accent</span>
            <div class="accent-swatches" role="radiogroup" aria-label="Accent" id="settings-accent">
              ${ACCENTS.map((a) => `<button class="accent-swatch" role="radio" aria-checked="false" data-value="${a.id}" title="${a.label}" aria-label="${a.label}"><span class="accent-dot" data-accent-dot="${a.id}"></span></button>`).join("")}
            </div>
          </div>
          <div class="settings-card">
            <span class="field-label">Glass surfaces</span>
            <select class="select" id="settings-glass">
              <option value="auto">Auto (disable below 60 fps)</option>
              <option value="on">Always on</option>
              <option value="off">Off</option>
            </select>
          </div>
          <div class="settings-card">
            <span class="field-label">Density</span>
            <select class="select" id="settings-density">
              <option value="comfortable">Comfortable</option>
              <option value="compact">Compact</option>
            </select>
          </div>
        </section>

        <section class="settings-section" id="sec-motion" aria-labelledby="sec-motion-title">
          <h2 class="settings-section-title" id="sec-motion-title">Motion and performance</h2>
          <div class="settings-card">
            <span class="field-label">Motion</span>
            <select class="select" id="settings-motion">
              <option value="auto">Auto (follow system)</option>
              <option value="reduced">Reduced</option>
              <option value="off">Off</option>
            </select>
          </div>
          <div class="settings-card">
            <span class="field-label">Show fps</span>
            <select class="select" id="settings-fps">
              <option value="off">Off</option>
              <option value="auto">Auto (below 55)</option>
              <option value="always">Always</option>
            </select>
          </div>
          <div class="settings-card">
            <span class="field-label">Pixel-ratio cap</span>
            <select class="select" id="settings-dpr">
              <option value="auto">Auto</option>
              <option value="1">1</option>
              <option value="1.5">1.5</option>
              <option value="2">2</option>
            </select>
          </div>
          <div class="settings-card">
            <span class="field-label">MSAA</span>
            <select class="select" id="settings-msaa">
              <option value="on">On</option>
              <option value="off">Off</option>
            </select>
          </div>
        </section>

        <section class="settings-section" id="sec-shortcuts" aria-labelledby="sec-shortcuts-title">
          <h2 class="settings-section-title" id="sec-shortcuts-title">Shortcuts</h2>
          <div class="card" id="shortcut-list"></div>
        </section>

        <section class="settings-section" id="sec-doctor" aria-labelledby="sec-doctor-title">
          <h2 class="settings-section-title" id="sec-doctor-title">Prerequisite doctor</h2>
          <div id="doctor-list"></div>
        </section>

        <section class="settings-section" id="sec-about" aria-labelledby="sec-about-title">
          <h2 class="settings-section-title" id="sec-about-title">About</h2>
          <div class="card settings-about">
            <strong>VehicleForge</strong>
            <span class="text-faint">GTA asset converter - viewer, converter and addon packager.</span>
          </div>
        </section>

        <div class="unsaved-bar" id="unsaved-bar" hidden>
          <span class="text-dim">Unsaved changes</span>
          <span class="spacer"></span>
          <button class="btn" id="settings-discard">Discard</button>
          <button class="btn btn-primary" id="settings-save">Save settings</button>
        </div>
      </div>
    </div>
  `;

  const section = root.querySelector("#settings-section") as HTMLElement;
  const nav = root.querySelector("#settings-nav") as HTMLElement;
  const content = root.querySelector("#settings-content") as HTMLElement;
  const unsavedBar = root.querySelector("#unsaved-bar") as HTMLElement;
  let settings: BridgeSettings = { ...(state.settings ?? {}) };
  let checks: BridgeCheckResult[] = [];
  let dirty = false;

  // Left rail: section navigation with scroll-spy.
  nav.innerHTML = SECTIONS.map(
    (s) => `<button class="settings-nav-item" data-section="${s.id}">${iconMarkup(s.icon)}<span>${s.label}</span></button>`,
  ).join("");
  const navItems = Array.from(nav.querySelectorAll<HTMLButtonElement>(".settings-nav-item"));
  for (const item of navItems) {
    item.addEventListener("click", () => {
      document.getElementById(`sec-${item.dataset.section}`)?.scrollIntoView({ behavior: "smooth", block: "start" });
    });
  }
  content.addEventListener("scroll", () => {
    let current = SECTIONS[0].id;
    for (const s of SECTIONS) {
      const el = document.getElementById(`sec-${s.id}`);
      if (el && el.getBoundingClientRect().top - content.getBoundingClientRect().top <= 80) current = s.id;
    }
    for (const item of navItems) {
      item.setAttribute("aria-current", String(item.dataset.section === current));
    }
  });

  const fields = KEYS.map((def) => {
    const wrap = document.createElement("div");
    wrap.className = "settings-card";
    wrap.innerHTML = html`
      <label class="path-input field">
        <span class="field-label">${def.label}</span>
        <input class="input" data-key="${def.key}" value="${settings[def.key] ?? ""}"
          placeholder="Not set" />
        <span class="settings-hint">${def.hint}</span>
      </label>
      <div class="row-tight">
        <button class="btn btn-icon" data-browse="${def.key}" aria-label="Browse for ${def.label}" data-tip="Browse">${iconSized("folder", "sm")}</button>
        <button class="btn btn-icon" data-reveal="${def.key}" aria-label="Reveal ${def.label}" data-tip="Reveal in Explorer">${iconSized("reveal", "sm")}</button>
        <button class="btn btn-icon" data-clear="${def.key}" aria-label="Clear ${def.label}" data-tip="Clear">${iconSized("close", "sm")}</button>
      </div>
      <div class="check-line" data-check="${def.key}"></div>
    `;
    section.appendChild(wrap);
    return { def, wrap };
  });

  const saveBtn = root.querySelector("#settings-save") as HTMLButtonElement;
  const discardBtn = root.querySelector("#settings-discard") as HTMLButtonElement;
  const detectBtn = root.querySelector("#settings-detect") as HTMLButtonElement;

  // Appearance: theme (segmented), accent (swatches), glass, density.
  const themeGroup = root.querySelector("#settings-theme") as HTMLElement;
  const accentGroup = root.querySelector("#settings-accent") as HTMLElement;
  const glassSelect = root.querySelector("#settings-glass") as HTMLSelectElement;
  const densitySelect = root.querySelector("#settings-density") as HTMLSelectElement;
  const motionSelect = root.querySelector("#settings-motion") as HTMLSelectElement;
  const fpsSelect = root.querySelector("#settings-fps") as HTMLSelectElement;
  const dprSelect = root.querySelector("#settings-dpr") as HTMLSelectElement;
  const msaaSelect = root.querySelector("#settings-msaa") as HTMLSelectElement;

  const app = appearance.get();
  glassSelect.value = app.glass;
  densitySelect.value = app.density;
  motionSelect.value = app.motion;
  fpsSelect.value = "off";
  dprSelect.value = "auto";
  msaaSelect.value = "on";

  const setSegment = (group: HTMLElement, value: string) => {
    for (const b of group.querySelectorAll<HTMLButtonElement>(".segment")) {
      b.setAttribute("aria-checked", String(b.dataset.value === value));
    }
    moveSegmentPill(group);
  };
  const setAccent = (value: string) => {
    for (const b of accentGroup.querySelectorAll<HTMLButtonElement>(".accent-swatch")) {
      b.setAttribute("aria-checked", String(b.dataset.value === value));
    }
  };

  /** M4: sliding pill inside the segmented control. */
  function moveSegmentPill(group: HTMLElement): void {
    const active = group.querySelector<HTMLElement>('[aria-checked="true"]');
    if (!active) return;
    let pill = group.querySelector<HTMLElement>(".segmented-pill");
    if (!pill) {
      pill = document.createElement("div");
      pill.className = "segmented-pill";
      group.prepend(pill);
    }
    const grect = group.getBoundingClientRect();
    const rect = active.getBoundingClientRect();
    pill.style.width = `${rect.width}px`;
    pill.style.transform = `translateX(${rect.left - grect.left - 2}px)`;
    pill.style.opacity = "1";
  }
  setSegment(themeGroup, app.theme);
  setAccent(app.accent);
  requestAnimationFrame(() => moveSegmentPill(themeGroup));

  function currentInputs(): BridgeSettings {
    const out: BridgeSettings = { ...settings };
    for (const { def } of fields) {
      const input = root.querySelector(`input[data-key="${def.key}"]`) as HTMLInputElement;
      out[def.key] = input.value.trim() || undefined;
    }

    const theme = themeGroup.querySelector<HTMLButtonElement>('[aria-checked="true"]')?.dataset.value ?? "system";
    out.theme = theme === "system" ? undefined : (theme as BridgeSettings["theme"]);
    out.glass = glassSelect.value as BridgeSettings["glass"];
    out.accent = accentGroup.querySelector<HTMLButtonElement>('[aria-checked="true"]')?.dataset.value as BridgeSettings["accent"];
    out.density = densitySelect.value as BridgeSettings["density"];
    out.motion = motionSelect.value as BridgeSettings["motion"];
    out.showFps = fpsSelect.value as BridgeSettings["showFps"];
    out.pixelRatioCap = dprSelect.value as BridgeSettings["pixelRatioCap"];
    out.msaa = msaaSelect.value as BridgeSettings["msaa"];
    return out;
  }

  function markDirty(on: boolean): void {
    dirty = on;
    unsavedBar.hidden = !on;
  }

  async function liveValidate(): Promise<void> {
    const next = currentInputs();
    if (bridge.available) {
      try {
        settings = await bridge.saveSettings(next);
        state.settings = settings;
        checks = await bridge.runDoctor();
      } catch {
        /* host absent */
      }
    }
    for (const { def } of fields) {
      const line = root.querySelector(`[data-check="${def.key}"]`) as HTMLElement;
      if (!line) continue;
      if (!bridge.available) {
        line.innerHTML = `<span class="text-faint">Validated in the app host</span>`;
        continue;
      }
      // Match the doctor check by its P-id embedded in the code, e.g. PRE-P1-MISSING.
      const match = checks.find((c) => c.code.includes(`PRE-${def.checkCode}-`));
      const icon = levelIcon(match?.level);
      line.innerHTML = match
        ? `${icon}<span>${escapeHtml(match.message)}</span>`
        : `<span class="text-faint">Not checked yet</span>`;
    }
  }

  async function save(): Promise<void> {
    const next = currentInputs();
    if (bridge.available) {
      try {
        settings = await bridge.saveSettings(next);
        state.settings = settings;
        toast({ title: "Settings saved", kind: "ok" });
        markDirty(false);
      } catch (err) {
        toast({ title: String(err), kind: "error" });
      }
    } else {
      settings = next;
      state.settings = next;
      toast({ title: "Browser dev mode: settings are not persisted.", kind: "warn" });
      markDirty(false);
    }
    await liveValidate();
  }

  for (const input of root.querySelectorAll<HTMLInputElement>("input[data-key]")) {
    input.addEventListener("change", () => {
      markDirty(true);
      void liveValidate();
    });
  }

  for (const btn of root.querySelectorAll<HTMLButtonElement>("[data-browse]")) {
    btn.addEventListener("click", async () => {
      if (!bridge.available) return;
      const dir = await bridge.pickDirectory();
      if (dir) {
        const input = root.querySelector(
          `input[data-key="${btn.dataset.browse}"]`,
        ) as HTMLInputElement;
        input.value = dir;
        markDirty(true);
        await liveValidate();
      }
    });
  }

  for (const btn of root.querySelectorAll<HTMLButtonElement>("[data-clear]")) {
    btn.addEventListener("click", () => {
      const input = root.querySelector(
        `input[data-key="${btn.dataset.clear}"]`,
      ) as HTMLInputElement;
      input.value = "";
      markDirty(true);
      void liveValidate();
    });
  }

  for (const btn of root.querySelectorAll<HTMLButtonElement>("[data-reveal]")) {
    btn.addEventListener("click", async () => {
      const input = root.querySelector(
        `input[data-key="${btn.dataset.reveal}"]`,
      ) as HTMLInputElement;
      const path = input.value.trim();
      if (!path || !bridge.available) return;
      await bridge.revealInExplorer(path).catch(() => undefined);
    });
  }

  detectBtn.addEventListener("click", async () => {
    if (!bridge.available) return;
    const detected = await bridge.detectDefaults().catch(() => ({} as BridgeSettings));
    for (const { def } of fields) {
      const input = root.querySelector(`input[data-key="${def.key}"]`) as HTMLInputElement;
      const value = detected[def.key];
      if (value) input.value = value;
    }
    markDirty(true);
    toast({ title: "Auto-detected paths filled in; review and save.", kind: "ok" });
    await liveValidate();
  });

  saveBtn.addEventListener("click", () => void save());
  discardBtn.addEventListener("click", () => {
    for (const { def } of fields) {
      const input = root.querySelector(`input[data-key="${def.key}"]`) as HTMLInputElement;
      input.value = settings[def.key] ?? "";
    }
    markDirty(false);
    void liveValidate();
  });

  // Appearance changes apply live.
  themeGroup.addEventListener("click", (ev) => {
    const btn = (ev.target as HTMLElement).closest<HTMLButtonElement>(".segment");
    if (!btn) return;
    setSegment(themeGroup, btn.dataset.value ?? "system");
    const theme = btn.dataset.value as AppearanceState["theme"];
    if (theme === "system") {
      delete document.documentElement.dataset.theme;
      localStorage.removeItem("vf-theme");
    } else {
      document.documentElement.dataset.theme = theme;
      localStorage.setItem("vf-theme", theme);
    }
    appearance.set({ theme });
    markDirty(true);
  });

  accentGroup.addEventListener("click", (ev) => {
    const btn = (ev.target as HTMLElement).closest<HTMLButtonElement>(".accent-swatch");
    if (!btn) return;
    const accent = (btn.dataset.value ?? "indigo") as AppearanceState["accent"];
    setAccent(accent);
    if (accent === "indigo") delete document.documentElement.dataset.accent;
    else document.documentElement.dataset.accent = accent;
    appearance.set({ accent });
    markDirty(true);
  });

  const applyGlass = () => {
    document.documentElement.dataset.glass = glassSelect.value;
    localStorage.setItem("vf-glass", glassSelect.value);
    appearance.set({ glass: glassSelect.value as AppearanceState["glass"] });
    markDirty(true);
  };
  glassSelect.addEventListener("change", applyGlass);

  densitySelect.addEventListener("change", () => {
    document.documentElement.dataset.density = densitySelect.value;
    appearance.set({ density: densitySelect.value as AppearanceState["density"] });
    markDirty(true);
  });

  motionSelect.addEventListener("change", () => {
    document.documentElement.dataset.motion = motionSelect.value;
    appearance.set({ motion: motionSelect.value as AppearanceState["motion"] });
    markDirty(true);
  });

  fpsSelect.addEventListener("change", () => {
    localStorage.setItem("vf-show-fps", fpsSelect.value);
    const chip = document.querySelector("#status-fps") as HTMLElement | null;
    if (chip) chip.hidden = fpsSelect.value === "off";
    markDirty(true);
  });

  dprSelect.addEventListener("change", () => {
    localStorage.setItem("vf-dpr-cap", dprSelect.value);
    const v = (window as unknown as { vfViewer?: { setPixelRatioCap(cap: "auto" | "1" | "1.5" | "2"): void } }).vfViewer;
    v?.setPixelRatioCap(dprSelect.value as "auto" | "1" | "1.5" | "2");
    markDirty(true);
  });
  msaaSelect.addEventListener("change", () => markDirty(true));

  // Apply the persisted fps/dpr preferences.
  const savedFps = localStorage.getItem("vf-show-fps");
  if (savedFps) fpsSelect.value = savedFps;
  const savedDpr = localStorage.getItem("vf-dpr-cap");
  if (savedDpr) dprSelect.value = savedDpr;

  // Shortcut list (fed by the registry).
  const shortcutList = root.querySelector("#shortcut-list") as HTMLElement;
  const renderShortcuts = () => {
    const items = listShortcuts();
    shortcutList.innerHTML = items.length
      ? items
          .map(
            (s) => `<div class="report-row"><span class="report-code">${escapeHtml(s.combo)}</span><span>${escapeHtml(s.label)}</span></div>`,
          )
          .join("")
      : `<div class="empty">No shortcuts registered</div>`;
  };
  renderShortcuts();

  // Doctor list
  const doctorList = root.querySelector("#doctor-list") as HTMLElement;
  if (bridge.available) {
    void bridge
      .runDoctor()
      .then((results) => {
        checks = results;
        doctorList.replaceChildren();
        for (const c of results) {
          const row = document.createElement("div");
          row.className = "report-row";
          row.innerHTML = `${levelIcon(c.level)}<span class="report-code">${escapeHtml(c.code)}</span>
            <span>${escapeHtml(c.message)}</span>`;
          doctorList.appendChild(row);
        }
      })
      .catch(() => {
        doctorList.innerHTML = `<div class="empty">Doctor unavailable</div>`;
      });
  } else {
    doctorList.innerHTML = `<div class="empty">Doctor runs inside the VehicleForge app host</div>`;
  }

  void liveValidate();
}

function levelIcon(level?: string): string {
  if (level === "Blocked") return iconSized("error", "sm");
  if (level === "Warning") return iconSized("warn", "sm");
  return iconSized("check", "sm");
}

function escapeHtml(s: string): string {
  return s.replace(/[&<>"']/g, (c) =>
    ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[c] ?? c,
  );
}
