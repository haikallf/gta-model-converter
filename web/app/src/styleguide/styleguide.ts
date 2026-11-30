/** Style guide: every component and state, both themes. Dev check page (C2.7, U3). */

import { iconMarkup, iconSized } from "../icons/icons.js";
import { toast } from "../ui/overlay.js";
import { openCommandPalette } from "../ui/overlay.js";

const html = String.raw;

export function renderStyleGuide(root: HTMLElement): void {
  root.innerHTML = html`
    <div class="styleguide">
      <div class="row" class="row justify-between">
        <h1 class="settings-page-title">Style guide</h1>
        <button class="btn" id="sg-theme">Toggle theme</button>
      </div>

      <section class="sg-section">
        <h2 class="settings-section-title">Colour tokens</h2>
        <div class="sg-row" id="sg-swatches"></div>
      </section>

      <section class="sg-section">
        <h2 class="settings-section-title">Type scale</h2>
        <div class="stack-tight">
          <span class="text-display">28px Semibold — display</span>
          <span class="text-xl">20px Semibold — page title</span>
          <span class="text-lg">16px Medium — section title</span>
          <span class="text-md">14px Medium — emphasis</span>
          <span class="text-base">13px Regular — body (base)</span>
          <span class="text-sm text-dim">12px — secondary</span>
          <span class="text-xs text-faint">11px — hints</span>
          <span class="mono" class="text-sm">mono — paths and codes</span>
          <span class="tabular">Counts 0 1 2 3 4 5 6 7 8 9</span>
        </div>
      </section>

      <section class="sg-section">
        <h2 class="settings-section-title">Buttons</h2>
        <div class="sg-row">
          <button class="btn btn-primary">Primary</button>
          <button class="btn">Secondary</button>
          <button class="btn btn-ghost">Ghost</button>
          <button class="btn btn-danger">Danger</button>
          <button class="btn" disabled>Disabled</button>
          <button class="btn btn-icon" aria-label="Icon button">${iconSized("settings", "sm")}</button>
        </div>
      </section>

      <section class="sg-section">
        <h2 class="settings-section-title">Segmented control</h2>
        <div class="sg-row">
          <div class="segmented" role="radiogroup" aria-label="Segmented example">
            <button class="segment" role="radio" aria-checked="true">Auto</button>
            <button class="segment" role="radio" aria-checked="false">Reduced</button>
            <button class="segment" role="radio" aria-checked="false">Off</button>
          </div>
        </div>
      </section>

      <section class="sg-section">
        <h2 class="settings-section-title">Inputs and toggles</h2>
        <div class="sg-row">
          <input class="input" placeholder="Path placeholder" class="w-220" />
          <select class="select"><option>Select</option><option>B</option></select>
          <div class="toggle" role="switch" aria-checked="true" aria-label="Example toggle" tabindex="0" id="sg-toggle"></div>
          <div class="toggle" role="switch" aria-checked="false" aria-label="Example toggle off" tabindex="0" id="sg-toggle-off"></div>
          <input type="color" value="#3F4B5B" aria-label="Colour" />
        </div>
      </section>

      <section class="sg-section">
        <h2 class="settings-section-title">Chips, badges, status</h2>
        <div class="sg-row">
          <span class="chip">60 fps</span>
          <span class="chip">12,580 tris</span>
          <span class="badge">dam</span>
          <span class="status status-ok">${iconSized("check", "sm")} OK</span>
          <span class="status status-warn status-breathe">${iconSized("warn", "sm")}<span class="status-dot"></span> Warning</span>
          <span class="status status-error">${iconSized("error", "sm")} Blocked</span>
        </div>
      </section>

      <section class="sg-section">
        <h2 class="settings-section-title">Report rows</h2>
        <div class="card">
          <div class="report-row">${iconSized("warn", "sm")}<span class="report-code">VF-GLTF-201</span><span>Diffuse texture not found; using base colour.</span></div>
          <div class="report-row">${iconSized("error", "sm")}<span class="report-code">VF-ERR-404</span><span>File could not be read.</span></div>
          <div class="report-row">${iconSized("check", "sm")}<span class="report-code">VF-GLTF-100</span><span>Exported glTF.</span></div>
        </div>
      </section>

      <section class="sg-section">
        <h2 class="settings-section-title">Toast, progress, skeleton</h2>
        <div class="sg-row">
          <div class="toast"><span class="toast-title">Toast message</span></div>
          <div class="progress w-200"><div class="progress-bar" style="transform:scaleX(0.6)"></div></div>
          <div class="skeleton" class="w-120 h-16"></div>
          <button class="btn" id="sg-toast">Fire toast</button>
          <button class="btn" id="sg-palette">Open palette</button>
        </div>
      </section>

      <section class="sg-section">
        <h2 class="settings-section-title">Empty state</h2>
        <div class="card">
          <div class="empty">
            <div class="empty-title">No model loaded</div>
            <div>Open a DFF or drop a .glb here</div>
          </div>
        </div>
      </section>

      <section class="sg-section">
        <h2 class="settings-section-title">Glass (surface demo)</h2>
        <div class="sg-row">
          <div class="glass sg-glass">Glass surface</div>
        </div>
      </section>

      <section class="sg-section">
        <h2 class="settings-section-title">Icons</h2>
        <div class="sg-row">
          ${["cube", "car", "convert", "batch", "report", "library", "settings", "search", "command", "bell", "brush", "ruler", "chart", "keyboard", "wizard", "external", "copy", "drop"]
            .map((n) => `<span class="chip" title="${n}">${iconMarkup(n as Parameters<typeof iconMarkup>[0])}</span>`)
            .join("")}
        </div>
      </section>
    </div>
  `;

  root.querySelector("#sg-theme")?.addEventListener("click", () => {
    const cur = document.documentElement.dataset.theme ?? "dark";
    const next = cur === "dark" ? "light" : "dark";
    document.documentElement.dataset.theme = next;
    localStorage.setItem("vf-theme", next);
  });

  // Colour swatches are built from the live token values, so the guide always
  // shows what the app actually renders.
  const swatchRow = root.querySelector("#sg-swatches") as HTMLElement | null;
  if (swatchRow) {
    const tokens: [string, string][] = [
      ["bg", "--bg"],
      ["surface-1", "--surface-1"],
      ["surface-2", "--surface-2"],
      ["surface-3", "--surface-3"],
      ["overlay", "--overlay"],
      ["accent", "--accent"],
      ["warn", "--status-warn"],
      ["error", "--status-error"],
      ["ok", "--status-ok"],
    ];
    for (const [label, token] of tokens) {
      const sw = document.createElement("div");
      sw.className = "sg-swatch";
      sw.style.background = `var(${token})`;
      if (token === "--accent") sw.style.color = "var(--accent-fg)";
      sw.appendChild(document.createTextNode(label));
      swatchRow.appendChild(sw);
    }
  }

  for (const id of ["#sg-toggle", "#sg-toggle-off"]) {
    const tg = root.querySelector(id) as HTMLElement | null;
    if (!tg) continue;
    tg.addEventListener("click", () => {
      const on = tg.getAttribute("aria-checked") !== "true";
      tg.setAttribute("aria-checked", String(on));
    });
    tg.addEventListener("keydown", (e) => {
      if (e.key === " " || e.key === "Enter") {
        e.preventDefault();
        tg.click();
      }
    });
  }

  root.querySelector("#sg-toast")?.addEventListener("click", () =>
    toast({ title: "Toast message", detail: "with a detail line", kind: "ok" }),
  );

  root.querySelector("#sg-palette")?.addEventListener("click", () =>
    openCommandPalette([
      { id: "a", label: "Go to Viewer", run: () => undefined },
      { id: "b", label: "Open file", hint: "Ctrl+O", run: () => undefined },
      { id: "c", label: "Toggle theme", run: () => undefined },
    ]),
  );
}


