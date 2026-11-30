/* Component library (11-ui-revamp-plan.md §5). Framework-free factories that
   return real DOM elements, own their state and expose `destroy()`.
   Each component carries every state (hover/focus/pressed/disabled/loading/
   empty/error/success) in CSS; the factories handle behaviour only. */

import { h } from "./dom.js";
import { enter, exit, kf, reduced } from "./motion.js";
import { openMenu, type MenuItem } from "./overlay.js";

/* ---------- Button ---------- */

export interface ButtonOptions {
  label?: string;
  icon?: string;
  variant?: "primary" | "secondary" | "ghost" | "danger";
  size?: "sm" | "md" | "lg";
  disabled?: boolean;
  loading?: boolean;
  onClick?(): void;
  tip?: string;
}

export interface Component {
  el: HTMLElement;
  destroy(): void;
}

export function Button(o: ButtonOptions): Component {
  const btn = h("button", { class: "btn" });
  if (o.variant) btn.classList.add(`btn-${o.variant}`);
  if (o.size) btn.classList.add(`btn-${o.size}`);
  if (o.disabled) btn.disabled = true;
  if (o.tip) btn.dataset.tip = o.tip;

  const label = h("span", { text: o.label ?? "" });
  const spinner = h("span", { class: "icon spinner", html: '<svg class="icon spinner" viewBox="0 0 24 24" fill="none" aria-hidden="true"><path d="M12 4a8 8 0 1 0 8 8"/></svg>' });

  if (o.icon) btn.insertAdjacentHTML("afterbegin", o.icon);
  btn.appendChild(label);
  if (o.loading) {
    btn.classList.add("is-loading");
    btn.appendChild(spinner);
  }

  const onClick = (ev: MouseEvent) => {
    if (btn.disabled) return;
    o.onClick?.();
  };
  btn.addEventListener("click", onClick);

  return {
    el: btn,
    destroy() {
      btn.removeEventListener("click", onClick);
      btn.remove();
    },
  };
}

/* ---------- Toggle switch ---------- */

export interface SwitchOptions {
  checked: boolean;
  label?: string;
  onChange?(checked: boolean): void;
}

export function Switch(o: SwitchOptions): Component {
  const sw = h("button", {
    class: "toggle",
    attrs: {
      role: "switch",
      "aria-checked": String(o.checked),
      ...(o.label ? { "aria-label": o.label } : {}),
    },
  });
  const set = (next: boolean) => {
    sw.setAttribute("aria-checked", String(next));
    o.onChange?.(next);
  };
  const onClick = () => set(sw.getAttribute("aria-checked") !== "true");
  const onKey = (ev: KeyboardEvent) => {
    if (ev.key === " " || ev.key === "Enter") {
      ev.preventDefault();
      onClick();
    }
  };
  sw.addEventListener("click", onClick);
  sw.addEventListener("keydown", onKey);

  return {
    el: sw,
    destroy() {
      sw.removeEventListener("click", onClick);
      sw.removeEventListener("keydown", onKey);
      sw.remove();
    },
  };
}

/* ---------- Segmented control (radio group) ---------- */

export interface SegmentedOption {
  value: string;
  label: string;
}

export interface SegmentedOptions {
  options: SegmentedOption[];
  value: string;
  onChange?(value: string): void;
}

export function Segmented(o: SegmentedOptions): Component {
  const group = h("div", { class: "segmented", attrs: { role: "radiogroup" } });
  const pill = h("div", { class: "segmented-pill", attrs: { "aria-hidden": "true" } });
  group.appendChild(pill);

  let current = o.value;
  const buttons = new Map<string, HTMLButtonElement>();

  const movePill = (animate = true) => {
    const active = buttons.get(current);
    if (!active) return;
    const grect = group.getBoundingClientRect();
    const rect = active.getBoundingClientRect();
    pill.style.width = `${rect.width}px`;
    pill.style.transform = `translateX(${rect.left - grect.left - 2}px)`;
    pill.style.opacity = "1";
    if (animate && !reduced() && typeof pill.animate === "function") {
      pill.animate([{ opacity: 0.6 }, { opacity: 1 }], { duration: 140, easing: "cubic-bezier(0.2,0.8,0.2,1)" });
    }
  };

  for (const opt of o.options) {
    const btn = h("button", {
      class: "segment",
      attrs: { role: "radio", "aria-checked": String(opt.value === current) },
      text: opt.label,
    });
    btn.addEventListener("click", () => {
      if (current === opt.value) return;
      current = opt.value;
      for (const [value, b] of buttons) b.setAttribute("aria-checked", String(value === current));
      movePill();
      o.onChange?.(current);
    });
    buttons.set(opt.value, btn);
    group.appendChild(btn);
  }

  requestAnimationFrame(() => movePill(false));

  return {
    el: group,
    destroy() {
      group.remove();
    },
  };
}

/* ---------- Custom select (WAI-ARIA listbox) ---------- */

export interface SelectOption {
  value: string;
  label: string;
  hint?: string;
}

export interface SelectOptions {
  options: SelectOption[];
  value: string;
  label?: string;
  onChange?(value: string): void;
}

export function Select(o: SelectOptions): Component {
  const wrap = h("div", { class: "select-wrap" });
  const button = h("button", {
    class: "select select-button",
    attrs: {
      role: "combobox",
      "aria-expanded": "false",
      "aria-haspopup": "listbox",
      ...(o.label ? { "aria-label": o.label } : {}),
    },
  });
  const value = h("span", { class: "select-value" });
  const caret = h("span", { class: "icon icon-sm", html: '<svg class="icon icon-sm" viewBox="0 0 24 24" fill="none" aria-hidden="true"><path d="M6 9l6 6 6-6"/></svg>' });
  button.append(value, caret);

  const current = () => o.options.find((opt) => opt.value === o.value);
  const paint = () => {
    const opt = current();
    value.textContent = opt?.label ?? "";
  };
  paint();

  let closeMenu: (() => void) | null = null;
  const onClick = () => {
    if (closeMenu) {
      closeMenu();
      return;
    }
    const items: MenuItem[] = o.options.map((opt) => ({
      label: opt.hint ? `${opt.label}  ·  ${opt.hint}` : opt.label,
      onSelect: () => {
        o.value = opt.value;
        paint();
        o.onChange?.(opt.value);
      },
    }));
    button.setAttribute("aria-expanded", "true");
    closeMenu = openMenu(items, button);
  };
  button.addEventListener("click", onClick);

  wrap.appendChild(button);

  return {
    el: wrap,
    destroy() {
      button.removeEventListener("click", onClick);
      closeMenu?.();
      wrap.remove();
    },
  };
}

/* ---------- Slider ---------- */

export interface SliderOptions {
  min: number;
  max: number;
  step?: number;
  value: number;
  label?: string;
  format?(value: number): string;
  onChange?(value: number): void;
}

export function Slider(o: SliderOptions): Component {
  const wrap = h("div", { class: "slider" });
  const input = h("input", {
    class: "slider-input",
    attrs: {
      type: "range",
      min: String(o.min),
      max: String(o.max),
      step: String(o.step ?? 1),
      value: String(o.value),
      ...(o.label ? { "aria-label": o.label } : {}),
    },
  }) as HTMLInputElement;
  const readout = h("span", { class: "slider-value tabular", text: o.format ? o.format(o.value) : String(o.value) });

  const onInput = () => {
    const v = Number(input.value);
    readout.textContent = o.format ? o.format(v) : String(v);
    o.onChange?.(v);
  };
  input.addEventListener("input", onInput);

  wrap.append(input, readout);

  return {
    el: wrap,
    destroy() {
      input.removeEventListener("input", onInput);
      wrap.remove();
    },
  };
}

/* ---------- Progress ---------- */

export interface ProgressOptions {
  value?: number;
  indeterminate?: boolean;
  label?: string;
}

export function Progress(o: ProgressOptions): Component {
  const bar = h("div", { class: "progress", attrs: { role: "progressbar" } });
  const fill = h("div", { class: "progress-bar" });
  const pct = o.value ?? 0;
  fill.style.transform = `scaleX(${pct / 100})`;
  if (o.indeterminate) bar.classList.add("is-indeterminate");
  bar.setAttribute("aria-valuenow", String(pct));
  if (o.label) bar.setAttribute("aria-label", o.label);
  bar.appendChild(fill);

  return {
    el: bar,
    destroy() {
      bar.remove();
    },
  };
}

/* ---------- Badge / status pill ---------- */

export function StatusPill(level: "ok" | "warn" | "error", label: string): Component {
  const el = h("span", { class: `status status-${level}` });
  el.append(
    h("span", { class: "status-dot" }),
    h("span", { text: label }),
  );
  return { el, destroy() { el.remove(); } };
}

/* ---------- Empty state ---------- */

export interface EmptyStateOptions {
  title: string;
  description?: string;
  icon?: string;
  actionLabel?: string;
  onAction?(): void;
}

export function EmptyState(o: EmptyStateOptions): Component {
  const el = h("div", { class: "empty" });
  if (o.icon) el.insertAdjacentHTML("afterbegin", o.icon);
  el.appendChild(h("div", { class: "empty-title", text: o.title }));
  if (o.description) el.appendChild(h("div", { class: "text-faint", text: o.description }));
  if (o.actionLabel) {
    const btn = h("button", { class: "btn btn-primary", text: o.actionLabel });
    btn.addEventListener("click", () => o.onAction?.());
    el.appendChild(btn);
  }
  if (!reduced()) enter(el, kf.pageIn, { duration: 220 });
  return { el, destroy() { el.remove(); } };
}

/* ---------- Sheet (side panel overlay) ---------- */

export interface SheetOptions {
  title: string;
  side?: "left" | "right";
  content: HTMLElement;
  onClose?(): void;
}

export function Sheet(o: SheetOptions): Component {
  const backdrop = h("div", { class: "sheet-backdrop" });
  const sheet = h("aside", {
    class: `sheet sheet-${o.side ?? "right"}`,
    attrs: { role: "dialog", "aria-modal": "true", "aria-label": o.title },
  });
  const header = h("div", { class: "sheet-header" });
  header.append(h("span", { text: o.title }));
  const closeBtn = h("button", { class: "btn btn-ghost btn-icon", attrs: { "aria-label": "Close" }, text: "×" });
  header.appendChild(closeBtn);
  sheet.append(header, o.content);
  backdrop.appendChild(sheet);

  const onClose = () => {
    void exit(sheet, kf.slideUpOut, { duration: 220 }).then(() => backdrop.remove());
    o.onClose?.();
  };
  closeBtn.addEventListener("click", onClose);
  backdrop.addEventListener("click", (ev) => {
    if (ev.target === backdrop) onClose();
  });

  if (!reduced()) {
    enter(backdrop, kf.fadeIn, { duration: 140 });
    enter(sheet, kf.slideUpIn, { duration: 220 });
  }

  return {
    el: backdrop,
    destroy() {
      closeBtn.removeEventListener("click", onClose);
      backdrop.remove();
    },
  };
}
