import { bridge, type BridgeCheckResult, type BridgeSettings } from "../bridge/bridge.js";

const html = String.raw;

export interface WizardStep {
  key: PathKey;
  label: string;
  hint: string;
  checkCode: string;
  required: boolean;
}

/** Only the path-valued settings are edited in the wizard. */
type PathKey = "codeWalkerPath" | "legacyPath" | "enhancedPath" | "saPath" | "inputPath" | "outputPath";

/**
 * One step per required directory, in the order the app needs them.
 * Required = the app cannot work without it; optional = the feature is disabled
 * with a reason until it is set.
 */
export const WIZARD_STEPS: WizardStep[] = [
  {
    key: "saPath",
    label: "GTA San Andreas",
    hint: "Reference handling.cfg and stock models for comparison. Optional.",
    checkCode: "P4",
    required: false,
  },
  {
    key: "legacyPath",
    label: "GTA V Legacy",
    hint: "Stock vehicle templates and the replace/add-on paths.",
    checkCode: "P2",
    required: true,
  },
  {
    key: "enhancedPath",
    label: "GTA V Enhanced",
    hint: "Where the game test happens.",
    checkCode: "P3",
    required: true,
  },
  {
    key: "codeWalkerPath",
    label: "CodeWalker",
    hint: "Local copy only, never bundled (licence). Needed for V read/write.",
    checkCode: "P1",
    required: true,
  },
  {
    key: "inputPath",
    label: "Input models",
    hint: "Where your source models live. Used for batch conversion.",
    checkCode: "P5",
    required: false,
  },
  {
    key: "outputPath",
    label: "Output",
    hint: "Where converted files are written.",
    checkCode: "P6",
    required: true,
  },
];

export interface WizardResult {
  completed: boolean;
  settings: BridgeSettings;
}

/**
 * First-run wizard: one step per directory, auto-detected with confirmation,
 * browse button, live validation through the Doctor. The wizard never blocks the
 * app: the user can skip a step and the feature is disabled with a reason.
 */
export function runWizard(
  container: HTMLElement,
  onFinish: (result: WizardResult) => void,
): void {
  let index = 0;
  const draft: BridgeSettings = {};
  let checks: BridgeCheckResult[] = [];

  container.innerHTML = html`
    <div class="dialog-backdrop" id="wizard-backdrop">
      <div class="dialog" role="dialog" aria-modal="true" aria-labelledby="wizard-title">
        <div id="wizard-body"></div>
        <div style="display:flex;gap:var(--sp-2);justify-content:space-between;margin-top:var(--sp-6)">
          <button class="btn btn-ghost" id="wizard-skip">Skip setup</button>
          <div style="display:flex;gap:var(--sp-2)">
            <button class="btn" id="wizard-back">Back</button>
            <button class="btn btn-primary" id="wizard-next">Next</button>
          </div>
        </div>
      </div>
    </div>
  `;

  const body = container.querySelector("#wizard-body") as HTMLElement;
  const nextBtn = container.querySelector("#wizard-next") as HTMLButtonElement;
  const backBtn = container.querySelector("#wizard-back") as HTMLButtonElement;
  const skipBtn = container.querySelector("#wizard-skip") as HTMLButtonElement;

  function currentStep(): WizardStep {
    return WIZARD_STEPS[index];
  }

  function checkFor(code: string): BridgeCheckResult | undefined {
    return checks.find((c) => c.code.includes(`PRE-${code}-`));
  }

  async function validate(): Promise<void> {
    if (!bridge.available) return;
    try {
      await bridge.saveSettings({ ...draft });
      checks = await bridge.runDoctor();
    } catch {
      checks = [];
    }
  }

  async function render(): Promise<void> {
    const step = currentStep();
    const detected = draft[step.key] ?? "";
    const check = checkFor(step.checkCode);

    body.innerHTML = html`
      <div class="wizard-step">
        <div style="font-size:var(--fs-12);color:var(--text-faint)">
          Step ${index + 1} of ${WIZARD_STEPS.length}
        </div>
        <h2 id="wizard-title" style="font-size:var(--fs-18);font-weight:600;margin:0">${step.label}</h2>
        <p class="wizard-hint" style="margin:0">${step.hint}</p>
        <label class="path-input field">
          <span class="field-label">Folder</span>
          <input class="input" id="wizard-path" style="width:100%" value="${detected}"
            placeholder="Paste a path or use Browse" />
        </label>
        <div class="check-line" id="wizard-check"></div>
        <div style="display:flex;gap:var(--sp-2)">
          <button class="btn" id="wizard-browse">Browse</button>
          <button class="btn" id="wizard-detect">Auto-detect</button>
        </div>
      </div>
    `;

    const input = body.querySelector("#wizard-path") as HTMLInputElement;
    const checkLine = body.querySelector("#wizard-check") as HTMLElement;

    const paint = () => {
      const value = input.value.trim();
      if (!value) {
        checkLine.innerHTML = `<span class="text-faint">Not set yet</span>`;
        return;
      }
      if (!bridge.available) {
        checkLine.innerHTML = `<span class="text-faint">Validated in the app host</span>`;
        return;
      }
      const c = checkFor(step.checkCode);
      checkLine.innerHTML = c
        ? `${levelIcon(c.level)}<span>${escapeHtml(c.message)}</span>`
        : `<span class="text-faint">Not checked yet</span>`;
    };

    input.addEventListener("input", () => {
      draft[step.key] = input.value.trim() || undefined;
      paint();
    });
    input.addEventListener("change", async () => {
      draft[step.key] = input.value.trim() || undefined;
      await validate();
      paint();
    });

    body.querySelector("#wizard-browse")?.addEventListener("click", async () => {
      if (!bridge.available) return;
      const dir = await bridge.pickDirectory();
      if (dir) {
        input.value = dir;
        draft[step.key] = dir;
        await validate();
        paint();
      }
    });

    body.querySelector("#wizard-detect")?.addEventListener("click", async () => {
      if (!bridge.available) return;
      const detectedSettings = await bridge.detectDefaults().catch(() => ({} as BridgeSettings));
      const value = detectedSettings[step.key];
      if (value) {
        input.value = value;
        draft[step.key] = value;
      }
      await validate();
      paint();
    });

    await validate();
    paint();

    nextBtn.textContent = index === WIZARD_STEPS.length - 1 ? "Finish" : "Next";
    backBtn.disabled = index === 0;
  }

  nextBtn.addEventListener("click", async () => {
    if (index < WIZARD_STEPS.length - 1) {
      index++;
      await render();
    } else {
      await validate();
      onFinish({ completed: true, settings: draft });
    }
  });

  backBtn.addEventListener("click", async () => {
    if (index > 0) {
      index--;
      await render();
    }
  });

  skipBtn.addEventListener("click", () => {
    onFinish({ completed: false, settings: draft });
  });

  void render();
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
