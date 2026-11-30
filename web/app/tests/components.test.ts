import { beforeEach, describe, expect, it, vi } from "vitest";
import {
  Button,
  EmptyState,
  Progress,
  Segmented,
  Select,
  Slider,
  StatusPill,
  Switch,
} from "../src/ui/components.js";

/**
 * U3: every component must behave - keyboard operation, state changes and
 * accessible attributes (11-ui-revamp-plan.md §5, §9).
 */

beforeEach(() => {
  document.body.innerHTML = "";
});

describe("Button", () => {
  it("calls onClick", () => {
    const onClick = vi.fn();
    const btn = Button({ label: "Save", onClick });
    document.body.appendChild(btn.el);
    btn.el.click();
    expect(onClick).toHaveBeenCalledTimes(1);
  });

  it("does not call onClick when disabled", () => {
    const onClick = vi.fn();
    const btn = Button({ label: "Save", disabled: true, onClick });
    document.body.appendChild(btn.el);
    btn.el.click();
    expect(onClick).not.toHaveBeenCalled();
  });

  it("applies the variant class", () => {
    const btn = Button({ label: "Save", variant: "primary" });
    expect(btn.el.classList.contains("btn-primary")).toBe(true);
  });

  it("renders a spinner when loading", () => {
    const btn = Button({ label: "Saving", loading: true });
    expect(btn.el.classList.contains("is-loading")).toBe(true);
    expect(btn.el.querySelector(".spinner")).not.toBeNull();
  });
});

describe("Switch", () => {
  it("exposes the switch role and state", () => {
    const sw = Switch({ checked: false, label: "Grid" });
    document.body.appendChild(sw.el);
    expect(sw.el.getAttribute("role")).toBe("switch");
    expect(sw.el.getAttribute("aria-checked")).toBe("false");
    expect(sw.el.getAttribute("aria-label")).toBe("Grid");
  });

  it("toggles on click", () => {
    const onChange = vi.fn();
    const sw = Switch({ checked: false, onChange });
    document.body.appendChild(sw.el);
    sw.el.click();
    expect(sw.el.getAttribute("aria-checked")).toBe("true");
    expect(onChange).toHaveBeenCalledWith(true);
  });

  it("toggles on Space and Enter", () => {
    const sw = Switch({ checked: false });
    document.body.appendChild(sw.el);
    sw.el.dispatchEvent(new KeyboardEvent("keydown", { key: " " }));
    expect(sw.el.getAttribute("aria-checked")).toBe("true");
    sw.el.dispatchEvent(new KeyboardEvent("keydown", { key: "Enter" }));
    expect(sw.el.getAttribute("aria-checked")).toBe("false");
  });
});

describe("Segmented", () => {
  const options = [
    { value: "auto", label: "Auto" },
    { value: "off", label: "Off" },
  ];

  it("marks the current value as checked", () => {
    const seg = Segmented({ options, value: "off" });
    document.body.appendChild(seg.el);
    const checked = seg.el.querySelectorAll('[aria-checked="true"]');
    expect(checked.length).toBe(1);
    expect(checked[0].textContent).toBe("Off");
  });

  it("uses the radiogroup role", () => {
    const seg = Segmented({ options, value: "auto" });
    document.body.appendChild(seg.el);
    expect(seg.el.getAttribute("role")).toBe("radiogroup");
    expect(seg.el.querySelectorAll('[role="radio"]').length).toBe(2);
  });

  it("moves the selection on click and reports it", () => {
    const onChange = vi.fn();
    const seg = Segmented({ options, value: "auto", onChange });
    document.body.appendChild(seg.el);
    (seg.el.querySelectorAll(".segment")[1] as HTMLElement).click();
    expect(onChange).toHaveBeenCalledWith("off");
    expect(seg.el.querySelectorAll('[aria-checked="true"]').length).toBe(1);
  });
});

describe("Select", () => {
  const options = [
    { value: "studio", label: "Studio" },
    { value: "outdoor", label: "Outdoor" },
  ];

  it("shows the current value and uses the combobox role", () => {
    const sel = Select({ options, value: "studio", label: "Light preset" });
    document.body.appendChild(sel.el);
    expect(sel.el.querySelector(".select-value")?.textContent).toBe("Studio");
    const btn = sel.el.querySelector('[role="combobox"]') as HTMLElement;
    expect(btn.getAttribute("aria-haspopup")).toBe("listbox");
    expect(btn.getAttribute("aria-label")).toBe("Light preset");
  });

  it("opens a menu with one item per option", () => {
    const sel = Select({ options, value: "studio" });
    document.body.appendChild(sel.el);
    (sel.el.querySelector('[role="combobox"]') as HTMLElement).click();
    const menu = document.querySelector('[role="menu"]');
    expect(menu).not.toBeNull();
    expect(menu!.querySelectorAll('[role="menuitem"]').length).toBe(2);
  });
});

describe("Slider", () => {
  it("reports the value on input", () => {
    const onChange = vi.fn();
    const s = Slider({ min: 0, max: 10, value: 5, onChange });
    document.body.appendChild(s.el);
    const input = s.el.querySelector("input") as HTMLInputElement;
    input.value = "8";
    input.dispatchEvent(new Event("input"));
    expect(onChange).toHaveBeenCalledWith(8);
    expect(s.el.querySelector(".slider-value")?.textContent).toBe("8");
  });

  it("formats the readout", () => {
    const s = Slider({ min: 0, max: 10, value: 5, format: (v) => `${v} fps` });
    document.body.appendChild(s.el);
    expect(s.el.querySelector(".slider-value")?.textContent).toBe("5 fps");
  });
});

describe("Progress", () => {
  it("exposes the progressbar role and value", () => {
    const p = Progress({ value: 40, label: "Convert" });
    document.body.appendChild(p.el);
    expect(p.el.getAttribute("role")).toBe("progressbar");
    expect(p.el.getAttribute("aria-valuenow")).toBe("40");
    expect(p.el.getAttribute("aria-label")).toBe("Convert");
  });
});

describe("StatusPill", () => {
  it("always pairs the colour with a word", () => {
    const pill = StatusPill("warn", "2 warnings");
    document.body.appendChild(pill.el);
    expect(pill.el.className).toContain("status-warn");
    expect(pill.el.textContent).toContain("2 warnings");
  });
});

describe("EmptyState", () => {
  it("renders the title, description and action", () => {
    const onAction = vi.fn();
    const es = EmptyState({ title: "No model loaded", description: "Drop a .glb", actionLabel: "Open", onAction });
    document.body.appendChild(es.el);
    expect(es.el.querySelector(".empty-title")?.textContent).toBe("No model loaded");
    const btn = es.el.querySelector("button") as HTMLElement;
    btn.click();
    expect(onAction).toHaveBeenCalled();
  });
});
