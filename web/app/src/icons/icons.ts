/* Minimal inline SVG icon set (Lucide-style outline, 1.5px stroke, ISC-licensed style).
   Hand-drawn equivalents kept to the few icons the app needs; each is a simple
   geometric outline so no third-party bundle is required. */

export type IconName =
  | "folder"
  | "file"
  | "open"
  | "close"
  | "check"
  | "warn"
  | "error"
  | "info"
  | "sun"
  | "moon"
  | "grid"
  | "camera"
  | "eye"
  | "wireframe"
  | "bones"
  | "box"
  | "palette"
  | "parts"
  | "settings"
  | "spinner";

const paths: Record<IconName, string> = {
  folder: '<path d="M3 5h4l2 2h12v12H3z"/>',
  file: '<path d="M5 3h7l5 5v13H5z"/><path d="M12 3v5h5"/>',
  open: '<path d="M3 7V5h4l2 2h8v4"/><path d="M3 11h18l-2 8H5z"/>',
  close: '<path d="M5 5l14 14M19 5L5 19"/>',
  check: '<path d="M4 9l4 4 8-8"/>',
  warn: '<path d="M12 4l9 16H3z"/><path d="M12 11v4"/><circle cx="12" cy="17.5" r=".5"/>',
  error: '<circle cx="12" cy="12" r="8"/><path d="M9 9l6 6M15 9l-6 6"/>',
  info: '<circle cx="12" cy="12" r="8"/><path d="M12 11v5"/><circle cx="12" cy="8" r=".5"/>',
  sun: '<circle cx="12" cy="12" r="4"/><path d="M12 3v2M12 19v2M3 12h2M19 12h2M5.5 5.5l1.5 1.5M17 17l1.5 1.5M18.5 5.5L17 7M7 17l-1.5 1.5"/>',
  moon: '<path d="M20 13A8 8 0 1 1 11 4a6.5 6.5 0 0 0 9 9z"/>',
  grid: '<path d="M4 4h16v16H4z"/><path d="M4 10h16M4 15h16M10 4v16M15 4v16"/>',
  camera: '<path d="M4 8h4l2-3h4l2 3h4v11H4z"/><circle cx="12" cy="13" r="3"/>',
  eye: '<path d="M2 12s3.5-6 10-6 10 6 10 6-3.5 6-10 6S2 12 2 12z"/><circle cx="12" cy="12" r="2.5"/>',
  wireframe: '<path d="M4 8l8-4 8 4-8 4z"/><path d="M4 8v8l8 4 8-4V8"/><path d="M12 12v8"/>',
  bones: '<circle cx="6" cy="7" r="2"/><circle cx="18" cy="7" r="2"/><circle cx="6" cy="17" r="2"/><circle cx="18" cy="17" r="2"/><circle cx="12" cy="12" r="1.5"/><path d="M8 7h2.5M15.5 7H16M6 9v6M18 9v6M8 17h2.5"/>',
  box: '<path d="M4 8l8-4 8 4-8 4z"/><path d="M4 8v8l8 4 8-4V8"/><path d="M4 8l8 4 8-4"/>',
  palette: '<path d="M12 4a8 8 0 1 0 .5 16c1.5 0 2-1 1.5-2s0-2 1.5-2H19a2 2 0 0 0 2-2 8 8 0 0 0-9-10z"/><circle cx="8" cy="10" r=".5"/><circle cx="12" cy="8" r=".5"/><circle cx="16" cy="10" r=".5"/>',
  parts: '<path d="M4 4h7v7H4zM13 4h7v7h-7zM4 13h7v7H4zM13 13h7v7h-7z"/>',
  settings: '<circle cx="12" cy="12" r="3"/><path d="M12 3v3M12 18v3M3 12h3M18 12h3M5.5 5.5l2 2M16.5 16.5l2 2M18.5 5.5l-2 2M7.5 16.5l-2 2"/>',
  spinner: '<path d="M12 4a8 8 0 1 0 8 8" />',
};

export function icon(name: IconName): string {
  return `<svg class="icon" viewBox="0 0 24 24" aria-hidden="true">${paths[name]}</svg>`;
}

/** Decorative SVG: currentColor, 1.5px stroke via the .icon class. */
export function iconMarkup(name: IconName): string {
  return `<svg class="icon" viewBox="0 0 24 24" aria-hidden="true" fill="none">${paths[name]}</svg>`;
}
