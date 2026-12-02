import "./styles/tokens.css";
import "./styles/base.css";
import "./styles/layout.css";
import "./styles/app.css";
import { renderViewerPage } from "./app/viewerPage.js";
import { renderConvertPage } from "./app/convertPage.js";
import { renderSettingsPage, type SettingsState } from "./app/settingsPage.js";
import { renderStyleGuide } from "./styleguide/styleguide.js";
import { runWizard } from "./app/wizard.js";
import { bridge } from "./bridge/bridge.js";
import { iconMarkup, type IconName } from "./icons/icons.js";
import { openCommandPalette, registerShortcut, toast, type Command } from "./ui/overlay.js";
import { slidingIndicator, exit, enter, kf, reduced, type ExitHandle } from "./ui/motion.js";
import { appearance, session, applyAppearanceToDocument } from "./state/state.js";

export type Page = "convert" | "viewer" | "settings" | "styleguide";

export interface AppShell {
  setPage(page: Page): void;
  el: HTMLElement;
}

/** Page registry (U7): the rail reads from this; deferred pages register later. */
interface PageDef {
  id: Page;
  label: string;
  icon: IconName;
  devOnly?: boolean;
}

const PAGES: PageDef[] = [
  { id: "convert", label: "Import", icon: "convert" },
  { id: "settings", label: "Settings", icon: "settings" },
  { id: "styleguide", label: "Style", icon: "palette", devOnly: true },
];

// The Viewer is not a rail destination: it is the continuation of the Import
// flow (import → view → check → convert). It stays mounted; vf:navigate
// switches to it and the Import item stays highlighted.

/**
 * U1 rollout flag: `?ui=next` forces the new shell in the browser dev mode.
 * The flag is removed in U9 once the overhaul is the only UI.
 */
function nextUiEnabled(): boolean {
  return new URLSearchParams(window.location.search).get("ui") === "next";
}

/** The style guide is dev-only and never part of the production nav (4.1). */
function styleGuideVisible(): boolean {
  return import.meta.env.DEV || nextUiEnabled();
}

export function mountApp(root: HTMLElement): AppShell {
  const html = String.raw;
  root.innerHTML = html`
      <div class="app-shell">
      <div class="app-body">
      <nav class="rail" aria-label="Main navigation">
        <div class="rail-pill" aria-hidden="true"></div>
        ${PAGES.map((p) => railItem(p)).join("")}
        <div class="rail-footer">
          <button class="rail-item" data-page="__palette" data-tip="Command palette (Ctrl+K)" aria-label="Command palette">
            ${iconMarkup("command")}
            <span>Cmd</span>
          </button>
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

  function railItem(p: PageDef): string {
    const hidden = p.devOnly && !styleGuideVisible();
    return `<button class="rail-item" data-page="${p.id}" ${hidden ? "hidden" : ""} data-tip="${p.label}">
      ${iconMarkup(p.icon)}
      <span>${p.label}</span>
    </button>`;
  }

  const pageRoot = root.querySelector("#page-root") as HTMLElement;
  const state: SettingsState = {};

  // Pages stay mounted: switching only toggles visibility, so the viewer keeps
  // its loaded model, camera position and part-tree state.
  const pages = new Map<Page, HTMLElement>();
  for (const def of PAGES) {
    if (def.devOnly && !styleGuideVisible()) continue;
    const el = document.createElement("div");
    el.dataset.pageId = def.id;
    el.style.display = "none";
    el.style.height = "100%";
    pageRoot.appendChild(el);
    pages.set(def.id, el);
  }
  // The viewer mounts outside the registry: no rail entry, but still a page.
  const viewerEl = document.createElement("div");
  viewerEl.dataset.pageId = "viewer";
  viewerEl.style.display = "none";
  viewerEl.style.height = "100%";
  pageRoot.appendChild(viewerEl);
  pages.set("viewer", viewerEl);
  renderConvertPage(pages.get("convert")!);
  renderViewerPage(viewerEl);
  renderSettingsPage(pages.get("settings")!, state);
  if (styleGuideVisible()) renderStyleGuide(pages.get("styleguide")!);

  // M4: sliding active pill on the rail.
  const rail = root.querySelector(".rail") as HTMLElement;
  const pill = root.querySelector(".rail-pill") as HTMLElement;
  const indicator = slidingIndicator(rail, pill);

  /** The in-flight page-exit animation, cancellable on a new navigation. */
  let pendingExit: ExitHandle | null = null;

  const show = (page: Page) => {
    const nextEl = pages.get(page);
    if (!nextEl) return;

    // A pending exit must never block a new navigation (rapid clicks, or an
    // exit that was interrupted by a background tab).
    pendingExit?.cancel();
    pendingExit = null;

    const currentEl = pageRoot.querySelector<HTMLElement>("[data-page-id]:not([style*='none'])");

    // M6: out fade 80ms, in fade and rise 8px, 220ms. Viewer never unmounted.
    const doShow = () => {
      for (const [id, el] of pages) el.style.display = id === page ? "" : "none";
      // The viewer has no rail entry (it belongs to the Import flow): the
      // Import item stays highlighted while a model is being viewed.
      const railPage = page === "viewer" ? "convert" : page;
      const btn = rail.querySelector(`.rail-item[data-page="${railPage}"]`) as HTMLElement | null;
      if (btn) {
        for (const b of rail.querySelectorAll(".rail-item")) b.setAttribute("aria-current", "false");
        btn.setAttribute("aria-current", "page");
        indicator.moveTo(btn);
      }
      if (!reduced()) enter(nextEl, kf.pageIn, { duration: 220 });
      session.set({ currentPage: page });
      // Let the page react to becoming visible again (the viewer canvas needs a
      // resize after being hidden).
      document.dispatchEvent(new CustomEvent("vf:page-shown", { detail: { page } }));
    };

    if (currentEl && currentEl !== nextEl && !reduced()) {
      pendingExit = exit(currentEl, kf.pageOut, { duration: 80 });
      pendingExit.then(() => {
        pendingExit = null;
        doShow();
      });
    } else {
      doShow();
    }
  };

  for (const btn of root.querySelectorAll<HTMLButtonElement>(".rail-item[data-page]")) {
    btn.addEventListener("click", () => show(btn.dataset.page as Page));
  }

  root.querySelector('.rail-item[data-page="__palette"]')?.addEventListener("click", () => openCommandPalette(paletteCommands()));

  registerShortcut({
    id: "palette",
    combo: "ctrl+k",
    label: "Command palette",
    run: () => openCommandPalette(paletteCommands()),
  });

  function paletteCommands(): Command[] {
    const cmds: Command[] = PAGES.filter((p) => !p.devOnly || styleGuideVisible()).map((p) => ({
      id: `go-${p.id}`,
      label: `Go to ${p.label}`,
      run: () => show(p.id),
    }));
    cmds.push({
      id: "convert-browse",
      label: "Browse for a model to convert",
      hint: "Ctrl+Shift+O",
      run: () => {
        show("convert");
        document.dispatchEvent(new CustomEvent("vf:convert-browse"));
      },
    });
    cmds.push({
      id: "open",
      label: "Open file",
      hint: "Ctrl+O",
      run: () => document.dispatchEvent(new CustomEvent("vf:open")),
    });
    cmds.push({
      id: "toggle-theme",
      label: "Toggle theme",
      run: () => {
        const cur = document.documentElement.dataset.theme ?? "dark";
        const next = cur === "dark" ? "light" : "dark";
        document.documentElement.dataset.theme = next;
        localStorage.setItem("vf-theme", next);
        appearance.set({ theme: next });
      },
    });
    return cmds;
  }

  registerShortcut({
    id: "convert-browse",
    combo: "ctrl+shift+o",
    label: "Browse for a model to convert",
    run: () => {
      show("convert");
      document.dispatchEvent(new CustomEvent("vf:convert-browse"));
    },
  });

  registerShortcut({
    id: "open",
    combo: "ctrl+o",
    label: "Open file",
    run: () => document.dispatchEvent(new CustomEvent("vf:open")),
  });

  document.addEventListener("vf:navigate", (ev) => {
    show((ev as CustomEvent<Page>).detail);
  });

  const theme = localStorage.getItem("vf-theme") ?? "dark";
  document.documentElement.dataset.theme = theme;
  document.documentElement.dataset.glass = localStorage.getItem("vf-glass") ?? "auto";
  appearance.set({ theme: theme === "light" ? "light" : "dark" });
  applyAppearanceToDocument();

  // The host settings win over the browser defaults (the app is the source of truth).
  if (bridge.available) {
    void bridge.getSettings().then((settings) => {
      if (settings.theme) {
        document.documentElement.dataset.theme = settings.theme;
        localStorage.setItem("vf-theme", settings.theme);
        appearance.set({ theme: settings.theme });
      }

      if (settings.glass) {
        document.documentElement.dataset.glass = settings.glass;
        localStorage.setItem("vf-glass", settings.glass);
        appearance.set({ glass: settings.glass });
      }
    }).catch(() => undefined);
  }

  show("convert");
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
    el.className = "status status-warn status-breathe";
    el.innerHTML = `${iconMarkup("warn")}<span class="status-dot"></span><span>Browser dev mode &middot; prerequisites checked in the app host</span>`;
    return;
  }
  try {
    const checks = await bridge.runDoctor();
    const blocked = checks.filter((c) => c.level === "Blocked").length;
    const warn = checks.filter((c) => c.level === "Warning").length;
    const level = blocked > 0 ? "error" : warn > 0 ? "warn" : "ok";
    const iconName = level === "ok" ? "check" : "warn";
    const label =
      blocked > 0 ? `${blocked} blocked` : warn > 0 ? `${warn} warnings` : "Prerequisites OK";
    el.className = `status status-${level}${level !== "ok" ? " status-breathe" : ""}`;
    el.innerHTML = `${iconMarkup(iconName as IconName)}<span>${label}</span>`;
    el.title = checks.map((c) => `${c.code}: ${c.message}`).join("\n");
  } catch {
    el.className = "status status-warn";
    el.textContent = "Doctor unavailable";
  }
}

mountApp(document.getElementById("app") as HTMLElement);
