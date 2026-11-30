/* Icon registry (11-ui-revamp-plan.md S3.4). One outline set, 1.5px stroke,
   16/20/24px sizes, currentColor. All inline SVG strings elsewhere are removed.

   Hand-drawn Lucide-style geometric outlines so no third-party bundle is
   required; each is original work in the Lucide visual idiom. */

export type IconName =
  | "folder" | "file" | "open" | "close" | "check" | "check-draw" | "warn" | "error" | "info"
  | "sun" | "moon" | "grid" | "camera" | "eye" | "eye-off" | "wireframe" | "normals" | "bones"
  | "box" | "palette" | "parts" | "settings" | "spinner" | "caret" | "chevron-right"
  | "chevron-down" | "search" | "command" | "bell" | "plus" | "minus" | "trash" | "reveal"
  | "layers" | "sliders" | "zap" | "download" | "upload" | "refresh" | "play" | "pause" | "stop"
  | "maximize" | "panel-left" | "panel-right" | "pin" | "dot" | "brush" | "ruler" | "chart"
  | "cube" | "car" | "convert" | "batch" | "report" | "library" | "wizard" | "keyboard"
  | "external" | "copy" | "drop";

const paths: Record<IconName, string> = {
  folder: '<path d="M3 5h4l2 2h12v12H3z"/>',
  file: '<path d="M5 3h7l5 5v13H5z"/><path d="M12 3v5h5"/>',
  open: '<path d="M3 7V5h4l2 2h8v4"/><path d="M3 11h18l-2 8H5z"/>',
  close: '<path d="M5 5l14 14M19 5L5 19"/>',
  check: '<path d="M4 9l4 4 8-8"/>',
  "check-draw": '<path d="M4 9l4 4 8-8" pathLength="1"/>',
  warn: '<path d="M12 4l9 16H3z"/><path d="M12 11v4"/><circle cx="12" cy="17.5" r=".5"/>',
  error: '<circle cx="12" cy="12" r="8"/><path d="M9 9l6 6M15 9l-6 6"/>',
  info: '<circle cx="12" cy="12" r="8"/><path d="M12 11v5"/><circle cx="12" cy="8" r=".5"/>',
  sun: '<circle cx="12" cy="12" r="4"/><path d="M12 3v2M12 19v2M3 12h2M19 12h2M5.5 5.5l1.5 1.5M17 17l1.5 1.5M18.5 5.5L17 7M7 17l-1.5 1.5"/>',
  moon: '<path d="M20 13A8 8 0 1 1 11 4a6.5 6.5 0 0 0 9 9z"/>',
  grid: '<path d="M4 4h16v16H4z"/><path d="M4 10h16M4 15h16M10 4v16M15 4v16"/>',
  camera: '<path d="M4 8h4l2-3h4l2 3h4v11H4z"/><circle cx="12" cy="13" r="3"/>',
  eye: '<path d="M2 12s3.5-6 10-6 10 6 10 6-3.5 6-10 6S2 12 2 12z"/><circle cx="12" cy="12" r="2.5"/>',
  "eye-off": '<path d="M2 12s3.5-6 10-6 10 6 10 6-3.5 6-10 6S2 12 2 12z"/><path d="M4 4l16 16"/>',
  wireframe: '<path d="M4 8l8-4 8 4-8 4z"/><path d="M4 8v8l8 4 8-4V8"/><path d="M12 12v8"/>',
  normals: '<circle cx="12" cy="12" r="3"/><path d="M12 3v4M12 17v4M3 12h4M17 12h4"/>',
  bones: '<circle cx="6" cy="7" r="2"/><circle cx="18" cy="7" r="2"/><circle cx="6" cy="17" r="2"/><circle cx="18" cy="17" r="2"/><circle cx="12" cy="12" r="1.5"/><path d="M8 7h2.5M15.5 7H16M6 9v6M18 9v6M8 17h2.5"/>',
  box: '<path d="M4 8l8-4 8 4-8 4z"/><path d="M4 8v8l8 4 8-4V8"/><path d="M4 8l8 4 8-4"/>',
  palette: '<path d="M12 4a8 8 0 1 0 .5 16c1.5 0 2-1 1.5-2s0-2 1.5-2H19a2 2 0 0 0 2-2 8 8 0 0 0-9-10z"/><circle cx="8" cy="10" r=".5"/><circle cx="12" cy="8" r=".5"/><circle cx="16" cy="10" r=".5"/>',
  parts: '<path d="M4 4h7v7H4zM13 4h7v7h-7zM4 13h7v7H4zM13 13h7v7h-7z"/>',
  settings: '<circle cx="12" cy="12" r="3"/><path d="M12 3v3M12 18v3M3 12h3M18 12h3M5.5 5.5l2 2M16.5 16.5l2 2M18.5 5.5l-2 2M7.5 16.5l-2 2"/>',
  spinner: '<path d="M12 4a8 8 0 1 0 8 8"/>',
  caret: '<path d="M9 6l6 6-6 6"/>',
  "chevron-right": '<path d="M9 6l6 6-6 6"/>',
  "chevron-down": '<path d="M6 9l6 6 6-6"/>',
  search: '<circle cx="11" cy="11" r="6"/><path d="M15.5 15.5L21 21"/>',
  command: '<path d="M8 4a2 2 0 1 0 2 2v12a2 2 0 1 1-2-2h8a2 2 0 1 0 2 2V6a2 2 0 1 1-2 2H8z"/>',
  bell: '<path d="M6 10a6 6 0 0 1 12 0c0 4 1 5 2 6H4c1-1 2-2 2-6"/><path d="M10 19a2 2 0 0 0 4 0"/>',
  plus: '<path d="M12 5v14M5 12h14"/>',
  minus: '<path d="M5 12h14"/>',
  trash: '<path d="M4 7h16M6 7v13h12V7M9 7V4h6v3M10 11v6M14 11v6"/>',
  reveal: '<path d="M3 11h18l-2 8H5z"/><path d="M7 11l3-6h4l3 6"/>',
  layers: '<path d="M12 3l9 5-9 5-9-5z"/><path d="M3 12l9 5 9-5"/><path d="M3 16l9 5 9-5"/>',
  sliders: '<path d="M4 8h10M18 8h2M4 16h4M12 16h8"/><circle cx="16" cy="8" r="2"/><circle cx="10" cy="16" r="2"/>',
  zap: '<path d="M13 3L4 14h6l-1 7 9-11h-6z"/>',
  download: '<path d="M12 4v10M8 10l4 4 4-4"/><path d="M4 19h16"/>',
  upload: '<path d="M12 14V4M8 8l4-4 4 4"/><path d="M4 19h16"/>',
  refresh: '<path d="M20 12a8 8 0 1 1-2.3-5.6"/><path d="M20 3v5h-5"/>',
  play: '<path d="M7 5l12 7-12 7z"/>',
  pause: '<path d="M8 5v14M16 5v14"/>',
  stop: '<rect x="6" y="6" width="12" height="12" rx="1"/>',
  maximize: '<path d="M8 3H3v5M16 3h5v5M8 21H3v-5M16 21h5v-5"/>',
  "panel-left": '<rect x="3" y="4" width="18" height="16" rx="2"/><path d="M9 4v16"/>',
  "panel-right": '<rect x="3" y="4" width="18" height="16" rx="2"/><path d="M15 4v16"/>',
  pin: '<path d="M9 4h6l-1 7 3 3H7l3-3z"/><path d="M12 14v6"/>',
  dot: '<circle cx="12" cy="12" r="3"/>',
  brush: '<path d="M4 20c2-1 3-3 3-5M14 4l6 6-8 8-6-6z"/>',
  ruler: '<path d="M3 17L17 3l4 4L7 21z"/><path d="M8 12l2 2M11 9l2 2M14 6l2 2"/>',
  chart: '<path d="M4 20V10M10 20V4M16 20v-8M22 20H2"/>',
  cube: '<path d="M4 8l8-4 8 4-8 4z"/><path d="M4 8v8l8 4 8-4V8"/><path d="M4 8l8 4 8-4"/><path d="M12 12v8"/>',
  car: '<path d="M5 11l1.5-4A2 2 0 0 1 8.4 5.6h7.2a2 2 0 0 1 1.9 1.4L19 11"/><path d="M4 11h16v6H4z"/><circle cx="8" cy="17" r="1.5"/><circle cx="16" cy="17" r="1.5"/><path d="M9.5 17h5"/>',
  convert: '<path d="M4 8h12M13 4l4 4-4 4"/><path d="M20 16H8M11 12l-4 4 4 4"/>',
  batch: '<rect x="4" y="4" width="7" height="7" rx="1"/><rect x="13" y="4" width="7" height="7" rx="1"/><rect x="4" y="13" width="7" height="7" rx="1"/><rect x="13" y="13" width="7" height="7" rx="1"/>',
  report: '<path d="M6 3h9l4 4v14H6z"/><path d="M15 3v4h4"/><path d="M9 12h6M9 16h6M9 8h2"/>',
  library: '<path d="M4 4h5v16H4zM10 4h5v16h-5z"/><path d="M16 5l4 15"/>',
  wizard: '<path d="M15 4V2M15 4l4 1-1 4M9.5 9.5L8 11l1.5 1.5L11 11zM11 11l4-4M15 4a4 4 0 0 0-4 4c0 1 .5 2 1.5 2.5"/>',
  keyboard: '<rect x="2" y="7" width="20" height="12" rx="2"/><path d="M6 11h.01M10 11h.01M14 11h.01M18 11h.01M6 15h.01M18 15h.01M9 15h6"/>',
  external: '<path d="M14 4h6v6M20 4l-9 9"/><path d="M18 13v7H4V6h7"/>',
  copy: '<rect x="9" y="9" width="11" height="11" rx="2"/><path d="M5 15V5a1 1 0 0 1 1-1h10"/>',
  drop: '<path d="M12 3s6 7 6 11a6 6 0 0 1-12 0c0-4 6-11 6-11z"/>',
};

/** Decorative SVG: currentColor, 1.5px stroke via the `.icon` class. */
export function iconMarkup(name: IconName): string {
  return `<svg class="icon" viewBox="0 0 24 24" fill="none" aria-hidden="true">${paths[name]}</svg>`;
}

/** Same as iconMarkup; kept for backward compatibility with existing call sites. */
export function icon(name: IconName): string {
  return iconMarkup(name);
}

/** Icon at an explicit size class: `sm` (14), `md` (16), `lg` (20), `xl` (24). */
export function iconSized(name: IconName, size: "sm" | "md" | "lg" | "xl" = "md"): string {
  return `<svg class="icon icon-${size}" viewBox="0 0 24 24" fill="none" aria-hidden="true">${paths[name]}</svg>`;
}

export function eyeIcon(visible: boolean): string {
  return iconMarkup(visible ? "eye" : "eye-off");
}
