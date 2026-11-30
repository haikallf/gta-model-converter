import { bridge, type BridgeCheckResult, type BridgeSettings } from "../bridge/bridge.js";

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

export function renderSettingsPage(root: HTMLElement, state: SettingsState): void {
  root.innerHTML = html`
    <div class="settings-page">
      <h1 style="font-size:var(--fs-24);font-weight:600;margin:0 0 var(--sp-6)">Settings</h1>
      <div class="settings-section" id="settings-section"></div>
      <div style="display:flex;gap:var(--sp-2);margin-top:var(--sp-6)">
        <button class="btn" id="settings-detect">Auto-detect paths</button>
        <button class="btn btn-primary" id="settings-save">Save settings</button>
      </div>
      <div id="settings-message" class="check-line"></div>
      <h2 style="font-size:var(--fs-18);font-weight:600;margin:var(--sp-8) 0 var(--sp-3)">Appearance</h2>
      <div class="settings-section">
        <label class="field" style="max-width:280px">
          <span class="field-label">Theme</span>
          <select class="select" id="settings-theme">
            <option value="">Follow Windows</option>
            <option value="dark">Dark</option>
            <option value="light">Light</option>
          </select>
        </label>
        <label class="field" style="max-width:280px">
          <span class="field-label">Liquid glass surfaces</span>
          <select class="select" id="settings-glass">
            <option value="auto">Auto (disable below 60 fps)</option>
            <option value="on">Always on</option>
            <option value="off">Off</option>
          </select>
        </label>
      </div>
      <h2 style="font-size:var(--fs-18);font-weight:600;margin:var(--sp-8) 0 var(--sp-3)">Prerequisite doctor</h2>
      <div id="doctor-list"></div>
    </div>
  `;

  const section = root.querySelector("#settings-section") as HTMLElement;
  const message = root.querySelector("#settings-message") as HTMLElement;
  let settings: BridgeSettings = { ...(state.settings ?? {}) };
  let checks: BridgeCheckResult[] = [];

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
      <button class="btn" data-browse="${def.key}">Browse</button>
      <div class="check-line" data-check="${def.key}" style="grid-column:1/-1"></div>
    `;
    section.appendChild(wrap);
    return { def, wrap };
  });

  const saveBtn = root.querySelector("#settings-save") as HTMLButtonElement;
  const detectBtn = root.querySelector("#settings-detect") as HTMLButtonElement;

  // Appearance: theme and glass surfaces (D17/D18).
  const themeSelect = root.querySelector("#settings-theme") as HTMLSelectElement;
  const glassSelect = root.querySelector("#settings-glass") as HTMLSelectElement;
  themeSelect.value = settings.theme ?? "";
  glassSelect.value = settings.glass ?? "auto";

  function currentInputs(): BridgeSettings {
    const out: BridgeSettings = { ...settings };
    for (const { def } of fields) {
      const input = root.querySelector(`input[data-key="${def.key}"]`) as HTMLInputElement;
      out[def.key] = input.value.trim() || undefined;
    }

    out.theme = (themeSelect.value || undefined) as BridgeSettings["theme"];
    out.glass = glassSelect.value as BridgeSettings["glass"];
    return out;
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
        message.innerHTML = levelIcon("Ok") + "<span>Saved.</span>";
      } catch (err) {
        message.innerHTML = levelIcon("Blocked") + `<span>${escapeHtml(String(err))}</span>`;
      }
    } else {
      settings = next;
      state.settings = next;
      message.innerHTML = `<span class="text-faint">Browser dev mode: settings are not persisted.</span>`;
    }
    await liveValidate();
  }

  for (const input of root.querySelectorAll<HTMLInputElement>("input[data-key]")) {
    input.addEventListener("change", () => void liveValidate());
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
        await liveValidate();
      }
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
    message.innerHTML = levelIcon("Ok") + "<span>Auto-detected paths filled in; review and save.</span>";
    await liveValidate();
  });

  saveBtn.addEventListener("click", () => void save());

  const applyAppearance = () => {
    if (themeSelect.value) {
      document.documentElement.dataset.theme = themeSelect.value;
      localStorage.setItem("vf-theme", themeSelect.value);
    } else {
      delete document.documentElement.dataset.theme;
      localStorage.removeItem("vf-theme");
    }

    document.documentElement.dataset.glass = glassSelect.value;
    localStorage.setItem("vf-glass", glassSelect.value);
  };

  for (const sel of [themeSelect, glassSelect]) {
    sel.addEventListener("change", () => {
      applyAppearance();
      void save();
    });
  }
  applyAppearance();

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
  if (level === "Blocked") {
    return '<svg class="icon" style="width:14px;height:14px" viewBox="0 0 24 24" fill="none"><circle cx="12" cy="12" r="8"/><path d="M9 9l6 6M15 9l-6 6"/></svg>';
  }
  if (level === "Warning") {
    return '<svg class="icon" style="width:14px;height:14px" viewBox="0 0 24 24" fill="none"><path d="M12 4l9 16H3z"/><path d="M12 11v4"/></svg>';
  }
  return '<svg class="icon" style="width:14px;height:14px" viewBox="0 0 24 24" fill="none"><path d="M4 9l4 4 8-8"/></svg>';
}

function escapeHtml(s: string): string {
  return s.replace(/[&<>"']/g, (c) =>
    ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[c] ?? c,
  );
}
