import { describe, expect, it } from "vitest";
import {
  DARK,
  LIGHT,
  contrastRatio,
  relativeLuminance,
  type ThemeTokens,
} from "../src/styles/tokens.js";

/**
 * C2.8 + U1: every token pair that carries meaning must meet WCAG AA.
 * Body text needs 4.5:1, large text and UI parts (borders, icons) need 3:1.
 * Pairs extend to the new Obsidian Studio surfaces and the accent (11-ui-revamp-plan.md S3.1).
 */

interface Pair {
  name: string;
  fg: keyof ThemeTokens;
  bg: keyof ThemeTokens;
  min: number;
}

const PAIRS: Pair[] = [
  // Body and secondary text on all four surfaces
  { name: "text on bg", fg: "text", bg: "bg", min: 4.5 },
  { name: "text on surface-1", fg: "text", bg: "surface1", min: 4.5 },
  { name: "text on surface-2", fg: "text", bg: "surface2", min: 4.5 },
  { name: "text on surface-3", fg: "text", bg: "surface3", min: 4.5 },
  { name: "text on overlay", fg: "text", bg: "overlay", min: 4.5 },
  { name: "text-dim on bg", fg: "textDim", bg: "bg", min: 4.5 },
  { name: "text-dim on surface-1", fg: "textDim", bg: "surface1", min: 4.5 },
  { name: "text-dim on surface-2", fg: "textDim", bg: "surface2", min: 4.5 },
  { name: "text-faint on bg", fg: "textFaint", bg: "bg", min: 3 },
  { name: "text-faint on surface-1", fg: "textFaint", bg: "surface1", min: 3 },
  // Accent (inverse button): 4.5 as body-size text on the primary button
  { name: "accent-fg on accent", fg: "accentFg", bg: "accent", min: 4.5 },
  // Status tints: always paired with an icon and a label, but still need to read
  { name: "status-warn on surface-2", fg: "statusWarn", bg: "surface2", min: 3 },
  { name: "status-error on surface-2", fg: "statusError", bg: "surface2", min: 3 },
  { name: "status-ok on surface-2", fg: "statusOk", bg: "surface2", min: 3 },
];

const THEMES: [string, ThemeTokens][] = [
  ["dark", DARK],
  ["light", LIGHT],
];

describe.each(THEMES)("%s theme contrast", (themeName, theme) => {
  it.each(PAIRS)("$name meets the minimum ratio", (pair) => {
    const ratio = contrastRatio(theme[pair.fg], theme[pair.bg]);
    expect(
      ratio,
      `${themeName}: ${pair.fg} (${theme[pair.fg]}) on ${pair.bg} (${theme[pair.bg]}) = ${ratio.toFixed(2)}:1, needs ${pair.min}:1`,
    ).toBeGreaterThanOrEqual(pair.min);
  });
});

describe("relativeLuminance", () => {
  it("returns 0 for black and 1 for white", () => {
    expect(relativeLuminance("#000000")).toBeCloseTo(0, 5);
    expect(relativeLuminance("#FFFFFF")).toBeCloseTo(1, 5);
  });

  it("is symmetric in the contrast ratio", () => {
    expect(contrastRatio("#0A0A0A", "#EDEDED")).toBeCloseTo(
      contrastRatio("#EDEDED", "#0A0A0A"),
      6,
    );
  });

  it("gives black on white the maximum ratio of 21", () => {
    expect(contrastRatio("#000000", "#FFFFFF")).toBeCloseTo(21, 2);
  });
});
