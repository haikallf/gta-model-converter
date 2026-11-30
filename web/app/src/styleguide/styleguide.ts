/** Style guide: every component and state, both themes. Dev check page (C2.7). */

const html = String.raw;

export function renderStyleGuide(root: HTMLElement): void {
  root.innerHTML = html`
    <div class="styleguide">
      <div style="display:flex;justify-content:space-between;align-items:center">
        <h1 style="font-size:var(--fs-24);font-weight:600;margin:0">Style guide</h1>
        <button class="btn" id="sg-theme">Toggle theme</button>
      </div>

      <section class="sg-section">
        <h2 style="font-size:var(--fs-18);font-weight:600;margin:0">Colour tokens</h2>
        <div class="sg-row">
          <div class="sg-swatch" style="background:var(--bg)"><span>bg</span></div>
          <div class="sg-swatch" style="background:var(--bg-raised)"><span>raised</span></div>
          <div class="sg-swatch" style="background:var(--bg-sunken)"><span>sunken</span></div>
          <div class="sg-swatch" style="background:var(--line)"><span>line</span></div>
          <div class="sg-swatch" style="background:var(--text);color:var(--bg)"><span>text</span></div>
          <div class="sg-swatch" style="background:var(--accent);color:var(--accent-fg)"><span>accent</span></div>
          <div class="sg-swatch" style="background:var(--status-warn)"><span>warn</span></div>
          <div class="sg-swatch" style="background:var(--status-error)"><span>error</span></div>
          <div class="sg-swatch" style="background:var(--status-ok)"><span>ok</span></div>
        </div>
      </section>

      <section class="sg-section">
        <h2 style="font-size:var(--fs-18);font-weight:600;margin:0">Type scale</h2>
        <div style="display:flex;flex-direction:column;gap:4px">
          <span style="font-size:var(--fs-24);font-weight:600">24px Semibold — page title</span>
          <span style="font-size:var(--fs-18);font-weight:600">18px Semibold — section title</span>
          <span style="font-size:var(--fs-15);font-weight:500">15px Medium — emphasis</span>
          <span style="font-size:var(--fs-13)">13px Regular — body (base)</span>
          <span style="font-size:var(--fs-12);color:var(--text-dim)">12px — secondary</span>
          <span style="font-size:var(--fs-11);color:var(--text-faint)">11px — hints</span>
          <span class="mono" style="font-size:var(--fs-12)">mono — paths and codes</span>
          <span class="tabular">Counts 0 1 2 3 4 5 6 7 8 9</span>
        </div>
      </section>

      <section class="sg-section">
        <h2 style="font-size:var(--fs-18);font-weight:600;margin:0">Buttons</h2>
        <div class="sg-row">
          <button class="btn btn-primary">Primary</button>
          <button class="btn">Secondary</button>
          <button class="btn btn-ghost">Ghost</button>
          <button class="btn" disabled>Disabled</button>
        </div>
      </section>

      <section class="sg-section">
        <h2 style="font-size:var(--fs-18);font-weight:600;margin:0">Inputs and toggles</h2>
        <div class="sg-row">
          <input class="input" placeholder="Path placeholder" style="width:220px" />
          <select class="select"><option>Select</option><option>B</option></select>
          <div class="toggle" role="switch" aria-checked="true" aria-label="Example toggle"
            tabindex="0" id="sg-toggle"></div>
          <input type="color" value="#3F4B5B" aria-label="Colour" />
        </div>
      </section>

      <section class="sg-section">
        <h2 style="font-size:var(--fs-18);font-weight:600;margin:0">Status (icon + label)</h2>
        <div class="sg-row">
          <span class="status status-ok">${iconCheck()} OK</span>
          <span class="status status-warn">${iconWarn()} Warning</span>
          <span class="status status-error">${iconError()} Blocked</span>
        </div>
      </section>

      <section class="sg-section">
        <h2 style="font-size:var(--fs-18);font-weight:600;margin:0">Report rows</h2>
        <div class="card">
          <div class="report-row">${iconWarn()}<span class="report-code">VF-GLTF-201</span><span>Diffuse texture not found; using base colour.</span></div>
          <div class="report-row">${iconError()}<span class="report-code">VF-ERR-404</span><span>File could not be read.</span></div>
          <div class="report-row">${iconCheck()}<span class="report-code">VF-GLTF-100</span><span>Exported glTF.</span></div>
        </div>
      </section>

      <section class="sg-section">
        <h2 style="font-size:var(--fs-18);font-weight:600;margin:0">Chips, toast, progress</h2>
        <div class="sg-row">
          <span class="chip">60 fps</span>
          <span class="chip">12,580 tris</span>
          <div class="toast">Toast message</div>
          <div class="progress" style="width:200px"><div class="progress-bar" style="width:60%"></div></div>
        </div>
      </section>

      <section class="sg-section">
        <h2 style="font-size:var(--fs-18);font-weight:600;margin:0">Empty state</h2>
        <div class="card">
          <div class="empty">
            <div class="empty-title">No model loaded</div>
            <div>Open a DFF or drop a .glb here</div>
          </div>
        </div>
      </section>

      <section class="sg-section">
        <h2 style="font-size:var(--fs-18);font-weight:600;margin:0">Liquid glass (surface demo)</h2>
        <div class="sg-row">
          <div class="glass" style="padding:var(--sp-4);border-radius:var(--r-float)">Glass surface</div>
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

  const tg = root.querySelector("#sg-toggle") as HTMLElement;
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

function iconCheck(): string {
  return '<svg class="icon" style="width:14px;height:14px" viewBox="0 0 24 24" fill="none"><path d="M4 9l4 4 8-8"/></svg>';
}
function iconWarn(): string {
  return '<svg class="icon" style="width:14px;height:14px" viewBox="0 0 24 24" fill="none"><path d="M12 4l9 16H3z"/><path d="M12 11v4"/></svg>';
}
function iconError(): string {
  return '<svg class="icon" style="width:14px;height:14px" viewBox="0 0 24 24" fill="none"><circle cx="12" cy="12" r="8"/><path d="M9 9l6 6M15 9l-6 6"/></svg>';
}
