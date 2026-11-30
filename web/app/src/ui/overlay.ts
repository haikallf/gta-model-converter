/* Overlay layer (11-ui-revamp-plan.md §4.7, §8): a single portal root for
   dialogs, menus, tooltips, toasts; focus trap and restore. */

import { h } from "./dom.js";
import { enter, exit, kf, reduced } from "./motion.js";

let portal: HTMLElement | null = null;

/** The single overlay portal root (created lazily). */
export function overlayRoot(): HTMLElement {
  if (!portal) {
    portal = h("div", { class: "overlay-portal" });
    document.body.appendChild(portal);
  }
  return portal;
}

/* ---------- Toast stack (M10) ---------- */

const toastStack = new Map<HTMLElement, ReturnType<typeof setTimeout>>();

export interface ToastOptions {
  title: string;
  detail?: string;
  kind?: "info" | "ok" | "warn" | "error";
  actionLabel?: string;
  onAction?: () => void;
  /** ms; default 5000, 0 = sticky */
  duration?: number;
}

export function toast(o: ToastOptions | string): void {
  const opts: ToastOptions = typeof o === "string" ? { title: o } : o;
  const el = h("div", {
    class: "toast",
    attrs: { role: "status" },
  });
  const kind = opts.kind ?? "info";
  if (kind !== "info") el.classList.add(`toast-${kind}`);

  el.append(
    h("span", { class: `status-icon status-${kind === "ok" ? "ok" : kind === "error" ? "error" : "warn"}` }),
    h("span", { class: "toast-title", text: opts.title }),
  );
  if (opts.detail) el.append(h("span", { class: "toast-detail text-faint", text: opts.detail }));
  if (opts.actionLabel) {
    const btn = h("button", { class: "btn btn-ghost", text: opts.actionLabel });
    btn.addEventListener("click", () => {
      opts.onAction?.();
      dismiss();
    });
    el.append(btn);
  }

  const dismiss = () => {
    const t = toastStack.get(el);
    if (t) clearTimeout(t);
    toastStack.delete(el);
    void exit(el, kf.slideUpOut, { duration: 220 }).then(() => el.remove());
  };

  overlayRoot().querySelector(".toast-stack") ?? (() => {
    const stack = h("div", { class: "toast-stack", attrs: { role: "region", "aria-label": "Notifications" } });
    overlayRoot().appendChild(stack);
    return stack;
  })();

  const stack = overlayRoot().querySelector(".toast-stack") as HTMLElement;
  stack.appendChild(el);
  if (!reduced()) enter(el, kf.slideUpIn, { duration: 220 });

  const dur = opts.duration ?? 5000;
  if (dur > 0) toastStack.set(el, setTimeout(dismiss, dur));
}

/* ---------- Focus trap + restore ---------- */

const FOCUSABLE = 'button:not(:disabled), input:not(:disabled), select:not(:disabled), textarea:not(:disabled), [href], [tabindex]:not([tabindex="-1"])';

export function trapFocus(container: HTMLElement): () => void {
  const previouslyFocused = document.activeElement as HTMLElement | null;

  const onKeydown = (ev: KeyboardEvent) => {
    if (ev.key !== "Tab") return;
    const items = Array.from(container.querySelectorAll<HTMLElement>(FOCUSABLE))
      .filter((el) => el.offsetParent !== null);
    if (items.length === 0) return;
    const first = items[0];
    const last = items[items.length - 1];
    if (ev.shiftKey && document.activeElement === first) {
      ev.preventDefault();
      last.focus();
    } else if (!ev.shiftKey && document.activeElement === last) {
      ev.preventDefault();
      first.focus();
    }
  };

  container.addEventListener("keydown", onKeydown);
  const focusables = container.querySelectorAll<HTMLElement>(FOCUSABLE);
  focusables[0]?.focus();

  return () => {
    container.removeEventListener("keydown", onKeydown);
    previouslyFocused?.focus?.();
  };
}

/* ---------- Dialog (M11) ---------- */

export interface DialogOptions {
  title: string;
  content: HTMLElement;
  actions?: HTMLElement[];
  onClose?(): void;
}

export function openDialog(o: DialogOptions): () => void {
  const backdrop = h("div", { class: "dialog-backdrop" });
  const dialog = h("div", { class: "dialog", attrs: { role: "dialog", "aria-modal": "true", "aria-label": o.title } });
  dialog.append(h("h2", { class: "dialog-title", text: o.title }), o.content);

  const actionsRow = h("div", { class: "row", attrs: { style: "" } });
  actionsRow.classList.add("row");
  actionsRow.style.justifyContent = "flex-end";
  actionsRow.style.marginTop = "var(--sp-6)";
  for (const a of o.actions ?? []) actionsRow.append(a);
  if (o.actions?.length) dialog.append(actionsRow);

  backdrop.append(dialog);
  overlayRoot().appendChild(backdrop);

  const close = () => {
    void exit(backdrop, kf.fadeIn, { duration: 80, direction: "reverse" } as KeyframeAnimationOptions)
      .then(() => backdrop.remove());
    restore();
    o.onClose?.();
  };

  backdrop.addEventListener("click", (ev) => {
    if (ev.target === backdrop) close();
  });
  const restore = trapFocus(dialog);
  if (!reduced()) {
    enter(backdrop, kf.fadeIn, { duration: 80 });
    enter(dialog, kf.dialogIn, { duration: 220 });
  }
  dialog.dispatchEvent(new CustomEvent("vf:dialog-close", { detail: close }));
  (dialog as HTMLElement & { vfClose?: () => void }).vfClose = close;
  return close;
}

/* ---------- Menu / context menu ---------- */

export interface MenuItem {
  label: string;
  onSelect?(): void;
  danger?: boolean;
  disabled?: boolean;
}

export function openMenu(items: MenuItem[], anchor: HTMLElement): () => void {
  const menu = h("div", {
    class: "menu",
    attrs: { role: "menu" },
  });
  for (const item of items) {
    const btn = h("button", {
      class: `menu-item${item.danger ? " danger" : ""}`,
      attrs: { role: "menuitem", "aria-disabled": String(!!item.disabled) },
      text: item.label,
    });
    if (!item.disabled) btn.addEventListener("click", () => { item.onSelect?.(); close(); });
    else btn.disabled = true;
    menu.append(btn);
  }

  const rect = anchor.getBoundingClientRect();
  menu.style.position = "fixed";
  menu.style.top = `${rect.bottom + 4}px`;
  menu.style.left = `${Math.min(rect.left, window.innerWidth - 220)}px`;

  overlayRoot().appendChild(menu);
  if (!reduced()) enter(menu, kf.slideUpIn, { duration: 140 });

  const onDocClick = (ev: MouseEvent) => {
    if (!menu.contains(ev.target as Node)) close();
  };
  const onKey = (ev: KeyboardEvent) => {
    if (ev.key === "Escape") close();
  };
  requestAnimationFrame(() => document.addEventListener("click", onDocClick));
  document.addEventListener("keydown", onKey);

  const close = () => {
    document.removeEventListener("click", onDocClick);
    document.removeEventListener("keydown", onKey);
    void exit(menu, kf.fadeIn, { duration: 80, direction: "reverse" } as KeyframeAnimationOptions)
      .then(() => menu.remove());
  };
  return close;
}

/* ---------- Tooltip (hover + focus, role=tooltip) ---------- */

const tooltipEl = h("div", { class: "tooltip", attrs: { role: "tooltip" } });
let tooltipOwner: HTMLElement | null = null;
let tooltipTimer: ReturnType<typeof setTimeout> | null = null;

function showTooltip(target: HTMLElement): void {
  const text = target.getAttribute("data-tip") ?? target.getAttribute("aria-label");
  if (!text) return;
  tooltipOwner = target;
  tooltipEl.textContent = text;
  document.body.appendChild(tooltipEl);
  const rect = target.getBoundingClientRect();
  const isToolbar = target.closest(".viewer-toolbar") !== null;
  if (isToolbar) {
    tooltipEl.style.top = `${rect.bottom + 6}px`;
  } else {
    tooltipEl.style.top = `${rect.top - tooltipEl.offsetHeight - 6}px`;
  }
  tooltipEl.style.left = `${rect.left + rect.width / 2 - tooltipEl.offsetWidth / 2}px`;
  tooltipEl.style.opacity = "1";
}

function hideTooltip(): void {
  tooltipEl.style.opacity = "0";
  tooltipEl.remove();
  tooltipOwner = null;
}

document.addEventListener("pointerover", (ev) => {
  const target = (ev.target as HTMLElement).closest?.("[data-tip]") as HTMLElement | null;
  if (target && target !== tooltipOwner) {
    if (tooltipTimer) clearTimeout(tooltipTimer);
    tooltipTimer = setTimeout(() => showTooltip(target), 400);
  }
});

document.addEventListener("pointerout", (ev) => {
  const target = (ev.target as HTMLElement).closest?.("[data-tip]") as HTMLElement | null;
  if (target) {
    if (tooltipTimer) clearTimeout(tooltipTimer);
    hideTooltip();
  }
});

document.addEventListener("focusin", (ev) => {
  const target = (ev.target as HTMLElement).closest?.("[data-tip]") as HTMLElement | null;
  if (target) showTooltip(target);
});

document.addEventListener("focusout", hideTooltip);

/* ---------- Keyboard shortcut registry (feeds the command palette) ---------- */

export interface Shortcut {
  id: string;
  /** e.g. "ctrl+k", "ctrl+o". Modifiers: ctrl, shift, alt. */
  combo: string;
  label: string;
  run(): void;
}

const shortcuts = new Map<string, Shortcut>();

export function registerShortcut(s: Shortcut): () => void {
  shortcuts.set(s.id, s);
  return () => shortcuts.delete(s.id);
}

export function listShortcuts(): Shortcut[] {
  return [...shortcuts.values()];
}

function matches(combo: string, ev: KeyboardEvent): boolean {
  const parts = combo.toLowerCase().split("+");
  const key = parts[parts.length - 1];
  const needCtrl = parts.includes("ctrl");
  const needShift = parts.includes("shift");
  const needAlt = parts.includes("alt");
  const evKey = ev.key.toLowerCase();
  const keyOk =
    evKey === key ||
    (key.length === 1 && evKey === key) ||
    (key === "k" && evKey === "k");
  return keyOk && ev.ctrlKey === needCtrl && ev.shiftKey === needShift && ev.altKey === needAlt;
}

document.addEventListener("keydown", (ev) => {
  if (ev.target instanceof HTMLInputElement || ev.target instanceof HTMLTextAreaElement) return;
  for (const s of shortcuts.values()) {
    if (matches(s.combo, ev)) {
      ev.preventDefault();
      s.run();
      return;
    }
  }
});

/* ---------- Command palette (Ctrl+K, M18) ---------- */

export interface Command {
  id: string;
  label: string;
  hint?: string;
  run(): void;
}

export function openCommandPalette(commands: Command[]): void {
  const backdrop = h("div", { class: "palette-backdrop" });
  const palette = h("div", { class: "palette", attrs: { role: "dialog", "aria-modal": "true", "aria-label": "Command palette" } });
  const input = h("input", { class: "palette-input", attrs: { placeholder: "Type a command…", "aria-label": "Search commands" } });
  const list = h("div", { class: "palette-list", attrs: { role: "listbox" } });
  palette.append(input, list);
  backdrop.append(palette);
  overlayRoot().appendChild(backdrop);

  let active = 0;
  let filtered = commands;

  const render = () => {
    list.replaceChildren();
    filtered = commands.filter((c) =>
      c.label.toLowerCase().includes(input.value.trim().toLowerCase()),
    );
    active = Math.min(active, Math.max(0, filtered.length - 1));
    filtered.forEach((c, i) => {
      const item = h("div", {
        class: "palette-item",
        attrs: { role: "option", "aria-selected": String(i === active), "data-active": String(i === active) },
      });
      item.append(h("span", { text: c.label }));
      if (c.hint) item.append(h("span", { class: "text-faint spacer", text: c.hint }));
      item.addEventListener("click", () => { c.run(); close(); });
      list.append(item);
    });
    list.querySelector<HTMLElement>('[data-active="true"]')?.scrollIntoView({ block: "nearest" });
  };

  const close = () => {
    restore();
    void exit(backdrop, kf.fadeIn, { duration: 80, direction: "reverse" } as KeyframeAnimationOptions)
      .then(() => backdrop.remove());
  };

  input.addEventListener("input", () => { active = 0; render(); });
  input.addEventListener("keydown", (ev) => {
    if (ev.key === "Escape") { ev.preventDefault(); close(); }
    else if (ev.key === "ArrowDown") { ev.preventDefault(); active = (active + 1) % Math.max(1, filtered.length); render(); }
    else if (ev.key === "ArrowUp") { ev.preventDefault(); active = (active - 1 + Math.max(1, filtered.length)) % Math.max(1, filtered.length); render(); }
    else if (ev.key === "Enter") { ev.preventDefault(); filtered[active]?.run(); close(); }
  });
  backdrop.addEventListener("click", (ev) => { if (ev.target === backdrop) close(); });

  const restore = trapFocus(palette);
  if (!reduced()) {
    enter(backdrop, kf.fadeIn, { duration: 80 });
    enter(palette, kf.dialogIn, { duration: 220 });
  }
  render();
  input.focus();
}
