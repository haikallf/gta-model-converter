/* Motion module (11-ui-revamp-plan.md §6.3). Web Animations API, no library.
   Only `transform` and `opacity` are ever animated (rule 6.1).
   Every entry point has a reduced-motion path (instant or opacity-only). */

const DEFAULT_DURATION = 220;
const DEFAULT_EASING = "cubic-bezier(0.2, 0.8, 0.2, 1)";

/**
 * The Web Animations API is missing in some environments (jsdom, older
 * WebViews). Every helper degrades to an instant, no-op animation there.
 */
function hasWaapi(el: Element | null): boolean {
  return typeof el?.animate === "function";
}

export function reduced(): boolean {
  const mode = document.documentElement.dataset.motion;
  if (mode === "off") return true;
  if (mode === "reduced") return true;
  if (mode === "auto") return window.matchMedia("(prefers-reduced-motion: reduce)").matches;
  return false;
}

function opts(o?: KeyframeAnimationOptions): KeyframeAnimationOptions {
  return {
    duration: reduced() ? 0 : (o?.duration ?? DEFAULT_DURATION),
    easing: o?.easing ?? DEFAULT_EASING,
    fill: o?.fill ?? "both",
  };
}

/** Play an enter animation (transform/opacity only). Returns the Animation. */
export function enter(el: HTMLElement, kf: Keyframe[], o?: KeyframeAnimationOptions): Animation {
  if (!hasWaapi(el)) return null as unknown as Animation;
  // Cancel a running enter on the same element so rapid transitions do not stack.
  for (const running of el.getAnimations()) {
    if (running instanceof Animation && running.id === "vf-enter") running.cancel();
  }
  const a = el.animate(kf, { ...opts(o), id: "vf-enter" });
  a.finished
    .then(() => a.commitStyles?.())
    .catch(() => undefined);
  return a;
}

/**
 * Play an exit animation and resolve when the element can be removed.
 * Resolves after the animation ends, and also after a safety timeout, so a
 * throttled or interrupted animation (background tab, rapid clicks) can never
 * block the caller.
 *
 * The returned promise carries a `cancel` function: cancelling resolves the
 * promise immediately and stops the animation.
 */
export interface ExitHandle extends Promise<void> {
  cancel(): void;
}

export function exit(el: HTMLElement, kf: Keyframe[], o?: KeyframeAnimationOptions): ExitHandle {
  let animation: Animation | null = null;
  let timer: ReturnType<typeof setTimeout> | null = null;
  let settle: () => void = () => undefined;

  const promise = new Promise<void>((resolve) => {
    let settled = false;
    settle = () => {
      if (settled) return;
      settled = true;
      if (timer) clearTimeout(timer);
      resolve();
    };
    if (!hasWaapi(el)) {
      settle();
      return;
    }
    animation = el.animate(kf, { ...opts(o), fill: "forwards" });
    animation.finished.then(settle).catch(settle);
    // Safety net: the animation timeline can stall (hidden tab, throttled
    // background page). Never leave the caller waiting forever.
    const duration = Number(o?.duration ?? DEFAULT_DURATION);
    timer = setTimeout(settle, duration + 120);
  }) as ExitHandle;

  promise.cancel = () => {
    try {
      animation?.cancel();
    } catch {
      /* the animation may already be gone */
    }
    settle();
  };

  return promise;
}

/** Common keyframe sets used across the catalogue (M1–M20). */
export const kf = {
  pageIn: [
    { opacity: 0, transform: "translateY(8px)" },
    { opacity: 1, transform: "translateY(0)" },
  ],
  pageOut: [
    { opacity: 1, transform: "translateY(0)" },
    { opacity: 0, transform: "translateY(0)" },
  ],
  dialogIn: [
    { opacity: 0, transform: "scale(0.96)" },
    { opacity: 1, transform: "scale(1)" },
  ],
  dialogOut: [
    { opacity: 1, transform: "scale(1)" },
    { opacity: 0, transform: "scale(0.96)" },
  ],
  slideUpIn: [
    { opacity: 0, transform: "translateY(12px)" },
    { opacity: 1, transform: "translateY(0)" },
  ],
  slideUpOut: [
    { opacity: 1, transform: "translateY(0)" },
    { opacity: 0, transform: "translateY(12px)" },
  ],
  fadeIn: [{ opacity: 0 }, { opacity: 1 }],
} satisfies Record<string, Keyframe[]>;

/** Toast/list entrance; instant when reduced. */
export function rise(el: HTMLElement): void {
  enter(el, kf.slideUpIn, { duration: 220 });
}

/**
 * Sliding active indicator (M4): one absolutely positioned element moved with
 * `transform` measured from the active target's rect. The container must be
 * `position: relative`.
 */
export function slidingIndicator(container: HTMLElement, indicator: HTMLElement): {
  moveTo(el: HTMLElement): void;
} {
  const position = () => {
    const target = container.querySelector<HTMLElement>("[aria-current], [aria-selected='true'], .is-active");
    if (target) moveToEl(target, false);
  };

  const moveToEl = (el: HTMLElement, animate = true) => {
    const crect = container.getBoundingClientRect();
    const rect = el.getBoundingClientRect();
    const x = rect.left - crect.left;
    const y = rect.top - crect.top;
    if (reduced() || !animate || !hasWaapi(indicator)) {
      indicator.style.transform = `translate(${x}px, ${y}px)`;
      indicator.style.width = `${rect.width}px`;
      indicator.style.height = `${rect.height}px`;
      indicator.style.opacity = "1";
      return;
    }
    // Width/height snap instantly (layout props), position animates (composite).
    const from = getComputedStyle(indicator).transform;
    indicator.style.width = `${rect.width}px`;
    indicator.style.height = `${rect.height}px`;
    indicator.style.opacity = "1";
    indicator.animate(
      [
        { transform: from === "none" ? `translate(${x}px, ${y}px)` : from },
        { transform: `translate(${x}px, ${y}px)` },
      ],
      { duration: 220, easing: DEFAULT_EASING, fill: "forwards" },
    );
    indicator.style.transform = `translate(${x}px, ${y}px)`;
  };

  return {
    moveTo(el: HTMLElement) {
      moveToEl(el, true);
    },
  };

  function moveTo(el: HTMLElement): void {
    moveToEl(el, true);
  }
}

/**
 * Stagger-in (M8): animate up to `max` items with a 20 ms step.
 * Sets `--i` so CSS `animation-delay: calc(var(--i) * 20ms)` also works.
 */
export function stagger(items: Element[], step = 20, max = 12): void {
  if (reduced()) return;
  for (let i = 0; i < Math.min(items.length, max); i++) {
    const el = items[i] as HTMLElement;
    el.style.setProperty("--i", String(i));
    if (!hasWaapi(el)) continue;
    el.animate(
      [
        { opacity: 0, transform: "translateY(6px)" },
        { opacity: 1, transform: "translateY(0)" },
      ],
      { duration: 220, delay: i * step, easing: DEFAULT_EASING, fill: "backwards" },
    );
  }
}
