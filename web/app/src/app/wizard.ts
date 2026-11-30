import { bridge, type BridgeCheckResult, type BridgeSettings } from "../bridge/bridge.js";
import { iconSized } from "../icons/icons.js";
import { enter, exit, kf, reduced } from "../ui/motion.js";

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
 * First-run wizard (4.5): full-screen split. Left progress rail with the steps,
 * right content. The wizard never blocks the app: the user can skip a step and
 * the feature is disabled with a reason.
 */
export function runWizard(
  container: HTMLElement,
  onFinish: (result: WizardResult) => void,
): void {
  let index = 0;
  const draft: BridgeSettings = {};
  let checks: BridgeCheckResult[] = [];

  container.innerHTML = html`
    <div class="wizard">
      <div class="wizard-rail">
        <div class="wizard-brand">
          <span class="wizard-brand-mark">${iconSized("cube", "lg")}</span>
          <span class="wizard-brand-name">VehicleForge</span>
        </div>
        <div class="wizard-progress"><div class="wizard-progress-fill" id="wizard-progress"></div></div>
        <div class="wizard-steps" id="wizard-steps"></div>
        <div class="spacer"></div>
        <button class="btn btn-ghost" id="wizard-skip">Skip setup</button>
      </div>
      <div class="wizard-content">
        <div id="wizard-body"></div>
        <div class="row">
          <button class="btn" id="wizard-back">Back</button>
          <span class="spacer"></span>
          <button class="btn btn-primary" id="wizard-next">Next</button>
        </div>
      </div>
    </div>
  `;

  const body = container.querySelector("#wizard-body") as HTMLElement;
  const stepsEl = container.querySelector("#wizard-steps") as HTMLElement;
  const progressEl = container.querySelector("#wizard-progress") as HTMLElement;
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

  function renderSteps(): void {
    stepsEl.innerHTML = "";
    WIZARD_STEPS.forEach((step, i) => {
      const item = document.createElement("div");
      item.className = "wizard-step-item";
      if (i === index) item.classList.add("current");
      else if (i < index) item.classList.add("done");
      const mark = i < index ? iconSized("check", "sm") : `<span class="wizard-step-dot"></span>`;
      item.innerHTML = `${mark}<span>${escapeHtml(step.label)}</span>`;
      stepsEl.appendChild(item);
    });
    const ratio = WIZARD_STEPS.length > 1 ? index / (WIZARD_STEPS.length - 1) : 1;
    progressEl.style.transform = `scaleX(${ratio})`;
  }

  async function render(): Promise<void> {
    const step = currentStep();
    const detected = draft[step.key] ?? "";
    const check = checkFor(step.checkCode);

    const previous = body.firstElementChild as HTMLElement | null;
    if (previous && !reduced()) {
      await exit(previous, kf.pageOut, { duration: 80 });
    }

    body.innerHTML = html`
      <div class="wizard-step">
        <div class="wizard-eyebrow">Step ${index + 1} of ${WIZARD_STEPS.length}</div>
        <h1 id="wizard-title" class="wizard-title">${step.label}</h1>
        <p class="wizard-hint">${step.hint}</p>
        <label class="path-input field">
          <span class="field-label">Folder</span>
          <input class="input" id="wizard-path" value="${detected}"
            placeholder="Paste a path or use Browse" />
        </label>
        <div class="check-line" id="wizard-check"></div>
        <div class="row">
          <button class="btn" id="wizard-browse">Browse</button>
          <button class="btn" id="wizard-detect">Auto-detect</button>
        </div>
      </div>
    `;

    const stepEl = body.firstElementChild as HTMLElement;
    if (stepEl && !reduced()) enter(stepEl, kf.pageIn, { duration: 220 });
    renderSteps();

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
    input.focus();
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
  if (level === "Blocked") return iconSized("error", "sm");
  if (level === "Warning") return iconSized("warn", "sm");
  return iconSized("check", "sm");
}

function escapeHtml(s: string): string {
  return s.replace(/[&<>"']/g, (c) =>
    ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[c] ?? c,
  );
}
