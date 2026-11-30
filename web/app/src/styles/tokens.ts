/**
 * Colour tokens mirrored from web/app/src/styles/tokens.css.
 * The CSS file stays the source of truth for the UI; this mirror lets the
 * contrast test (C2.8) run without a browser.
 */

export interface ThemeTokens {
  bg: string;
  bgRaised: string;
  bgSunken: string;
  line: string;
  lineStrong: string;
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
  bg: "#0A0A0A",
  bgRaised: "#111111",
  bgSunken: "#070707",
  line: "#222222",
  lineStrong: "#333333",
  text: "#EDEDED",
  textDim: "#A1A1A1",
  textFaint: "#6B6B6B",
  accent: "#FFFFFF",
  accentFg: "#000000",
  statusWarn: "#C9A66B",
  statusError: "#D07A7A",
  statusOk: "#9AA39A",
};

export const LIGHT: ThemeTokens = {
  bg: "#FAFAFA",
  bgRaised: "#FFFFFF",
  bgSunken: "#F2F2F2",
  line: "#E4E4E4",
  lineStrong: "#CFCFCF",
  text: "#111111",
  textDim: "#5C5C5C",
  textFaint: "#8A8A8A",
  accent: "#000000",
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
