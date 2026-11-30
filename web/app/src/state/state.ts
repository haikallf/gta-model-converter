/* Session/UI state stores (11-ui-revamp-plan.md §8 "state/"). */

import { createStore } from "./store.js";
import type { BridgeSettings } from "../bridge/bridge.js";

export interface AppearanceState {
  theme: "system" | "dark" | "light";
  accent: "indigo" | "violet" | "cyan" | "teal" | "amber" | "rose" | "mono";
  glass: "auto" | "on" | "off";
  density: "comfortable" | "compact";
  motion: "auto" | "reduced" | "off";
  showFps: "off" | "auto" | "always";
  pixelRatioCap: "auto" | "1" | "1.5" | "2";
  msaa: "on" | "off";
}

export const DEFAULT_APPEARANCE: AppearanceState = {
  theme: "system",
  accent: "indigo",
  glass: "auto",
  density: "comfortable",
  motion: "auto",
  showFps: "off",
  pixelRatioCap: "auto",
  msaa: "on",
};

export const appearance = createStore<AppearanceState>(DEFAULT_APPEARANCE);

export interface SessionState {
  currentPage: string;
  currentFile?: string;
  settings?: BridgeSettings;
}

export const session = createStore<SessionState>({ currentPage: "viewer" });

/** Applies the appearance state to the document root (theme, accent, density). */
export function applyAppearanceToDocument(): void {
  const a = appearance.get();
  const root = document.documentElement;

  if (a.theme === "system") delete root.dataset.theme;
  else root.dataset.theme = a.theme;

  if (a.accent !== "indigo") root.dataset.accent = a.accent;
  else delete root.dataset.accent;

  root.dataset.density = a.density;

  root.dataset.glass = a.glass;
  root.dataset.motion = a.motion;
}

appearance.subscribe(() => applyAppearanceToDocument());
