import "./styles/tokens.css";
import "./styles/base.css";
import "./styles/app.css";
import { renderViewerPage } from "./app/viewerPage.js";
import { renderSettingsPage, type SettingsState } from "./app/settingsPage.js";
import { renderStyleGuide } from "./styleguide/styleguide.js";
import { runWizard } from "./app/wizard.js";
import { bridge } from "./bridge/bridge.js";

export type Page = "viewer" | "settings" | "styleguide";

export interface AppShell {
  setPage(page: Page): void;
  el: HTMLElement;
}

const html = String.raw;

function shell(): string {
  return html`
      <div class="app-shell">
      <div class="titlebar" id="titlebar" style="display:none"></div>
      <div class="app-body">
      <nav class="sidebar" aria-label="Main navigation">
        <button class="sidebar-item" data-page="viewer" aria-current="page">
          <svg class="icon" viewBox="0 0 24 24" fill="none"><path d="M4 8l8-4 8 4-8 4z"/><path d="M4 8v8l8 4 8-4V8"/><path d="M4 8l8 4 8-4"/></svg>
          <span>Viewer</span>
        </button>
        <button class="sidebar-item" data-page="settings">
          <svg class="icon" viewBox="0 0 24 24" fill="none"><circle cx="12" cy="12" r="3"/><path d="M12 3v3M12 18v3M3 12h3M18 12h3M5.5 5.5l2 2M16.5 16.5l2 2M18.5 5.5l-2 2M7.5 16.5l-2 2"/></svg>
          <span>Settings</span>
        </button>
        <button class="sidebar-item" data-page="styleguide" title="Style guide (dev)">
          <svg class="icon" viewBox="0 0 24 24" fill="none"><path d="M12 4a8 8 0 1 0 .5 16c1.5 0 2-1 1.5-2s0-2 1.5-2H19a2 2 0 0 0 2-2 8 8 0 0 0-9-10z"/></svg>
          <span>Style</span>
        </button>
        <div class="sidebar-footer">
          <button class="btn btn-ghost" id="btn-open">Open file</button>
        </div>
      </nav>
      <main id="page-root" class="page-root"></main>
      </div>
      <footer class="statusbar">
        <span id="status-checks" class="status"></span>
        <span class="spacer"></span>
        <span id="status-file" class="mono text-faint"></span>
        <span id="status-fps" class="chip" hidden></span>
      </footer>
      </div>
  `;
}

export function mountApp(root: HTMLElement): AppShell {
  root.innerHTML = shell();

  const pageRoot = root.querySelector("#page-root") as HTMLElement;
  const state: SettingsState = {};

  // Pages stay mounted: switching only toggles visibility, so the viewer keeps
  // its loaded model, camera position and part-tree state.
  const pages = new Map<Page, HTMLElement>();
  for (const id of ["viewer", "settings", "styleguide"] as Page[]) {
    const el = document.createElement("div");
    el.dataset.pageId = id;
    el.style.display = "none";
    el.style.height = "100%";
    pageRoot.appendChild(el);
    pages.set(id, el);
  }
  renderViewerPage(pages.get("viewer")!);
  renderSettingsPage(pages.get("settings")!, state);
  renderStyleGuide(pages.get("styleguide")!);

  const show = (page: Page) => {
    for (const [id, el] of pages) {
      el.style.display = id === page ? "" : "none";
    }
    for (const btn of root.querySelectorAll(".sidebar-item") as NodeListOf<HTMLElement>) {
      const active = btn.dataset.page === page;
      btn.setAttribute("aria-current", active ? "page" : "false");
    }
    // Let the page react to becoming visible again (the viewer canvas needs a
    // resize after being hidden).
    document.dispatchEvent(new CustomEvent("vf:page-shown", { detail: { page } }));
  };

  for (const btn of root.querySelectorAll(".sidebar-item") as NodeListOf<HTMLButtonElement>) {
    btn.addEventListener("click", () => show(btn.dataset.page as Page));
  }

  // Window controls are native (WPF caption); the web layer has no title bar
  // buttons anymore. The bridge method stays for compatibility.
  const minimize = root.querySelector("#btn-minimize") as HTMLButtonElement | null;
  const maximize = root.querySelector("#btn-maximize") as HTMLButtonElement | null;
  const close = root.querySelector("#btn-close") as HTMLButtonElement | null;
  minimize?.addEventListener("click", () => void bridge.windowAction("minimize"));
  maximize?.addEventListener("click", () => void bridge.windowAction("maximize"));
  close?.addEventListener("click", () => void bridge.windowAction("close"));

  root.querySelector("#btn-open")?.addEventListener("click", () => {
    void document.dispatchEvent(new CustomEvent("vf:open"));
  });

  document.addEventListener("vf:navigate", (ev) => {
    show((ev as CustomEvent<Page>).detail);
  });

  const theme = localStorage.getItem("vf-theme") ?? "dark";
  document.documentElement.dataset.theme = theme;
  document.documentElement.dataset.glass = localStorage.getItem("vf-glass") ?? "auto";

  // The host settings win over the browser defaults (the app is the source of truth).
  if (bridge.available) {
    void bridge.getSettings().then((settings) => {
      if (settings.theme) {
        document.documentElement.dataset.theme = settings.theme;
        localStorage.setItem("vf-theme", settings.theme);
      }

      if (settings.glass) {
        document.documentElement.dataset.glass = settings.glass;
        localStorage.setItem("vf-glass", settings.glass);
      }
    }).catch(() => undefined);
  }

  show("viewer");
  void refreshStatusBar(root);
  void maybeRunWizard(root);

  return { setPage: show, el: root };
}

/**
 * First run: the wizard appears when no directories are configured yet. The
 * "done" flag in localStorage is only a fallback for the browser dev mode: when
 * the app host reports empty settings, the wizard must show again (the user may
 * have deleted settings.json to reset).
 */
async function maybeRunWizard(root: HTMLElement): Promise<void> {
  const startWizard = () => {
    const overlay = document.createElement("div");
    overlay.id = "wizard-overlay";
    root.appendChild(overlay);
    runWizard(overlay, async (result) => {
      localStorage.setItem("vf-wizard-done", "1");
      overlay.remove();
      if (result.completed && bridge.available) {
        try {
          await bridge.saveSettings(result.settings);
        } catch {
          // the settings page can retry
        }
      }
      await refreshStatusBar(root);
    });
  };

  if (bridge.available) {
    try {
      const settings = await bridge.getSettings();
      // Only the directories count: the appearance defaults are always set.
      const configured = [
        settings.codeWalkerPath,
        settings.legacyPath,
        settings.enhancedPath,
        settings.saPath,
        settings.inputPath,
        settings.outputPath,
      ].some((v) => !!v);
      if (!configured) {
        startWizard();
        return;
      }

      localStorage.setItem("vf-wizard-done", "1");
      return;
    } catch {
      return;
    }
  }

  if (localStorage.getItem("vf-wizard-done") === "1") return;
  startWizard();
}

async function refreshStatusBar(root: HTMLElement): Promise<void> {
  const el = root.querySelector("#status-checks") as HTMLElement | null;
  if (!el) return;
  if (!bridge.available) {
    el.className = "status status-warn";
    el.innerHTML = `<svg class="icon" viewBox="0 0 24 24" fill="none"><path d="M12 4l9 16H3z"/><path d="M12 11v4"/></svg> <span>Browser dev mode &middot; prerequisites checked in the app host</span>`;
    return;
  }
  try {
    const checks = await bridge.runDoctor();
    const blocked = checks.filter((c) => c.level === "Blocked").length;
    const warn = checks.filter((c) => c.level === "Warning").length;
    const level = blocked > 0 ? "error" : warn > 0 ? "warn" : "ok";
    const icon =
      level === "ok"
        ? '<svg class="icon" viewBox="0 0 24 24" fill="none"><path d="M4 9l4 4 8-8"/></svg>'
        : '<svg class="icon" viewBox="0 0 24 24" fill="none"><path d="M12 4l9 16H3z"/><path d="M12 11v4"/></svg>';
    const label =
      blocked > 0 ? `${blocked} blocked` : warn > 0 ? `${warn} warnings` : "Prerequisites OK";
    el.className = `status status-${level}`;
    el.innerHTML = `${icon}<span>${label}</span>`;
    el.title = checks.map((c) => `${c.code}: ${c.message}`).join("\n");
  } catch {
    el.className = "status status-warn";
    el.textContent = "Doctor unavailable";
  }
}

mountApp(document.getElementById("app") as HTMLElement);
