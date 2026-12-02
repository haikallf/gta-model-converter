import { bridge, onSourceDropped } from "../bridge/bridge.js";
import { iconSized, type IconName } from "../icons/icons.js";
import { toast } from "../ui/overlay.js";

const html = String.raw;

/** L3: the three supported source flows, as import cards. */
const SOURCE_CARDS: { format: string; title: string; ext: string; gives: string; icon: IconName }[] = [
  { format: "sa", title: "GTA SA vehicle", ext: ".dff / .txd", gives: "→ V add-on, Legacy", icon: "car" },
  { format: "legacy", title: "GTA V Legacy vehicle", ext: ".yft / .ytd", gives: "→ GTA V Enhanced", icon: "cube" },
  { format: "enhanced", title: "GTA V Enhanced vehicle", ext: ".yft / .ytd", gives: "→ inspect & tweak", icon: "convert" },
];

/**
 * The Import screen (M8 flow rework): every import goes straight to the
 * viewer — the model is displayed, checked, and converted from there. This
 * page is the landing: a drop zone and the three format cards. Nothing else.
 */
export function renderConvertPage(root: HTMLElement): void {
  root.innerHTML = html`
    <div class="convert-page">
      <h1 class="convert-title">Import a vehicle</h1>
      <div class="text-faint">Drop a model to view it, inspect it, and convert it — all in the viewer.</div>

      <div class="convert-dropzone glass" id="import-dropzone">
        <span class="dropzone-icon">${iconSized("upload", "lg")}</span>
        <span class="dropzone-title">Drop a model here</span>
        <span class="text-faint text-xs">or</span>
        <button class="btn btn-primary" id="import-browse">Browse files</button>
      </div>

      <div class="convert-empty">
        <div class="convert-empty-title">Supported sources</div>
        <div class="source-cards">
          ${SOURCE_CARDS.map((c) => html`
            <button class="source-card" data-format="${c.format}">
              <span class="source-card-icon">${iconSized(c.icon, "lg")}</span>
              <span class="source-card-title">${c.title}</span>
              <span class="source-card-ext mono">${c.ext}</span>
              <span class="source-card-gives text-faint">${c.gives}</span>
            </button>
          `).join("")}
        </div>
      </div>
    </div>
  `;

  const dropzone = root.querySelector("#import-dropzone") as HTMLElement;

  async function browse(): Promise<void> {
    if (!bridge.available) {
      toast({ title: "File browsing needs the app host", kind: "error" });
      return;
    }

    const path = await bridge.pickFile();
    if (!path) return;
    importToViewer(path);
  }

  /** Hand the file to the engine and jump to the viewer. */
  function importToViewer(path: string): void {
    if (!/\.(dff|yft)$/i.test(path)) {
      toast({ title: "Only .dff and .yft models can be imported", kind: "error" });
      return;
    }

    // The host's OpenFile stages the glb and returns the result directly
    // (openPath does not post modelLoaded); the viewer page performs the load
    // and arms its Convert tab from sourcePath. We just switch to it.
    void bridge.openPath(path).then((res) => {
      if (res.error || !res.ok) {
        toast({ title: res.error ?? "Could not open the file", kind: "error" });
        return;
      }

      document.dispatchEvent(new CustomEvent("vf:open-path", {
        detail: { path: res.sourcePath ?? path, url: res.glbUrl },
      }));
      document.dispatchEvent(new CustomEvent("vf:navigate", { detail: "viewer" }));
    });
  }

  root.querySelector("#import-browse")?.addEventListener("click", () => void browse());

  // Drop onto this page: hand the File to the host (it posts sourceDropped
  // with the real path), then follow it to the viewer.
  root.addEventListener("dragover", (e) => {
    e.preventDefault();
    dropzone.classList.add("is-active");
  });
  root.addEventListener("dragleave", () => dropzone.classList.remove("is-active"));
  root.addEventListener("drop", (e) => {
    e.preventDefault();
    dropzone.classList.remove("is-active");
    const file = e.dataTransfer?.files?.[0];
    if (!file) return;
    if (bridge.available) {
      void bridge.sendDroppedFile(file).then((sent) => {
        if (sent) document.dispatchEvent(new CustomEvent("vf:navigate", { detail: "viewer" }));
      });
    } else {
      toast({ title: "Importing needs the app host (dev mode: drop a .glb in the viewer)", kind: "info" });
    }
  });

  // Source cards: clicking one opens the browse dialog.
  for (const card of root.querySelectorAll<HTMLButtonElement>(".source-card")) {
    card.addEventListener("click", () => void browse());
  }

  // The host resolved a drop into a real path while this page was open:
  // follow the model to the viewer.
  onSourceDropped((event) => {
    if (event.path && /\.(dff|yft)$/i.test(event.path)) {
      document.dispatchEvent(new CustomEvent("vf:navigate", { detail: "viewer" }));
    }
  });

  // Palette command wiring.
  document.addEventListener("vf:convert-browse", () => void browse());
}
