import { defineConfig } from "vitest/config";
import { resolve, dirname } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));

export default defineConfig({
  base: "./",
  resolve: {
    alias: {
      "@vehicleforge/viewer": resolve(here, "../viewer/src/index.ts"),
    },
  },
  build: {
    outDir: "dist",
    emptyOutDir: true,
  },
  server: {
    port: 5180,
  },
  test: {
    // The DOM helpers and the component library need a DOM (U3 tests).
    environment: "jsdom",
  },
});
