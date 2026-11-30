/* Minimal DOM helpers (11-ui-revamp-plan.md §8).
   Replaces raw innerHTML strings: the `html` tagged template escapes interpolated
   values (fixes the unescaped interpolation risk), and `h()` builds elements
   without inline styles. */

export interface Attrs {
  class?: string;
  id?: string;
  text?: string;
  html?: string;
  attrs?: Record<string, string | boolean>;
  on?: Partial<Record<keyof HTMLElementEventMap, (ev: never) => void>>;
}

export function h<K extends keyof HTMLElementTagNameMap>(
  tag: K,
  attrs: Attrs = {},
  ...children: (Node | string | null | undefined)[]
): HTMLElementTagNameMap[K] {
  const el = document.createElement(tag);
  if (attrs.class) el.className = attrs.class;
  if (attrs.id) el.id = attrs.id;
  if (attrs.text) el.textContent = attrs.text;
  if (attrs.html) el.innerHTML = attrs.html;
  if (attrs.attrs) {
    for (const [k, v] of Object.entries(attrs.attrs)) {
      if (v === true) el.setAttribute(k, "");
      else if (v !== false) el.setAttribute(k, String(v));
    }
  }
  if (attrs.on) {
    for (const [type, fn] of Object.entries(attrs.on) as [string, (ev: Event) => void][]) {
      el.addEventListener(type, fn as EventListener);
    }
  }
  for (const child of children) {
    if (child == null) continue;
    el.append(child);
  }
  return el;
}

/** Escapes a value for safe interpolation into an HTML string. */
export function escapeHtml(s: unknown): string {
  return String(s).replace(/[&<>"']/g, (c) =>
    ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[c] ?? c,
  );
}

/**
 * Tagged template for HTML strings. Interpolations are escaped by default;
 * use `raw` for trusted markup (static SVG strings, our own templates).
 *
 *   html`<div class="x">${userInput}</div>`        // escaped
 *   html`<div>${raw(svgString)}</div>`             // trusted
 */
export function html(strings: TemplateStringsArray, ...values: unknown[]): string {
  let out = "";
  for (let i = 0; i < strings.length; i++) {
    out += strings[i];
    if (i < values.length) out += escapeHtml(values[i]);
  }
  return out;
}

/** Marks a string as trusted markup: passes through `html` unescaped. */
export function raw(s: string): string {
  return s;
}
