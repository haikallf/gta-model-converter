/// <reference types="vite/client" />

/* Fallback minimal Vite env typing when vite/client types are unavailable
   (installed via the workspace root). Keeps `import.meta.env.DEV` typed. */

interface ImportMetaEnv {
  readonly DEV: boolean;
  readonly PROD: boolean;
  readonly MODE: string;
}

interface ImportMeta {
  readonly env: ImportMetaEnv;
}
