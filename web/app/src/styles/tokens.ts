/* Colour tokens mirrored from web/app/src/styles/tokens.css.
   The CSS file stays the source of truth for the UI; this mirror lets the
   contrast test run without a browser.

   The accent is oklch(0.74 0.15 var(--hue)) in dark and oklch(0.55 0.17
   var(--hue)) in light; the default hue is 265 (indigo). Hex equivalents here
   are sRGB conversions of that default hue so the contrast test can use the
   same WCAG math.
 */

/** sRGB conversion of oklch(0.74 0.15 265) — dark accent. */
const ACCENT_DARK = "#7B76F5";
/** sRGB conversion of oklch(0.55 0.17 265) — light accent. */
const ACCENT_LIGHT = "#6B5BE8";

export interface ThemeTokens {
  bg: string;
  surface1: string;
  surface2: string;
  surface3: string;
  overlay: string;
  text: string;
  textDim: string;
  textFaint: string;
  accent: string;
  accentFg: string;
  statusWarn: string;
  statusError: string;
  statusOk: string;
}

export const DARK: ThemeTokens = {
  bg: "#09090B",
  surface1: "#101013",
  surface2: "#16161A",
  surface3: "#1D1D22",
  overlay: "#232329",
  text: "#F2F2F4",
  textDim: "#A6A6AE",
  textFaint: "#74747D",
  accent: ACCENT_DARK,
  accentFg: "#0A0A0C",
  statusWarn: "#C9A66B",
  statusError: "#D07A7A",
  statusOk: "#7FA98A",
};

export const LIGHT: ThemeTokens = {
  bg: "#F6F6F7",
  surface1: "#FFFFFF",
  surface2: "#FFFFFF",
  surface3: "#F0F0F2",
  overlay: "#FFFFFF",
  text: "#111114",
  textDim: "#55555D",
  textFaint: "#80808A",
  accent: ACCENT_LIGHT,
  accentFg: "#FFFFFF",
  statusWarn: "#8A6A2B",
  statusError: "#A33B3B",
  statusOk: "#4F5B4F",
};

/** Relative luminance per WCAG 2.1. */
export function relativeLuminance(hex: string): number {
  const h = hex.replace("#", "");
  const full = h.length === 3 ? h.split("").map((c) => c + c).join("") : h;
  const channels = [0, 2, 4].map((i) => {
    const v = parseInt(full.slice(i, i + 2), 16) / 255;
    return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4);
  });
  return 0.2126 * channels[0] + 0.7152 * channels[1] + 0.0722 * channels[2];
}

/** Contrast ratio between two hex colours (1..21). */
export function contrastRatio(a: string, b: string): number {
  const la = relativeLuminance(a);
  const lb = relativeLuminance(b);
  const lighter = Math.max(la, lb);
  const darker = Math.min(la, lb);
  return (lighter + 0.05) / (darker + 0.05);
}
