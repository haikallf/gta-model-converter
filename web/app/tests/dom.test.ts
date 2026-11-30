import { describe, expect, it } from "vitest";
import { escapeHtml, h, html } from "../src/ui/dom.js";

/** U1: the DOM helpers (11-ui-revamp-plan.md §8) replace raw innerHTML strings. */

describe("h", () => {
  it("creates an element with a class and text", () => {
    const el = h("div", { class: "card", text: "hello" });
    expect(el.tagName).toBe("DIV");
    expect(el.className).toBe("card");
    expect(el.textContent).toBe("hello");
  });

  it("sets attributes and skips false values", () => {
    const el = h("button", { attrs: { "aria-pressed": "true", hidden: false, disabled: true } });
    expect(el.getAttribute("aria-pressed")).toBe("true");
    expect(el.hasAttribute("hidden")).toBe(false);
    expect(el.hasAttribute("disabled")).toBe(true);
  });

  it("appends string and node children, skipping nullish ones", () => {
    const child = h("span", { text: "child" });
    const el = h("div", {}, "text", child, null, undefined);
    expect(el.childNodes.length).toBe(2);
    expect(el.textContent).toBe("textchild");
  });

  it("wires event handlers", () => {
    let clicked = 0;
    const el = h("button", { on: { click: () => { clicked++; } } });
    el.dispatchEvent(new Event("click"));
    expect(clicked).toBe(1);
  });
});

describe("escapeHtml", () => {
  it("escapes the HTML-significant characters", () => {
    expect(escapeHtml('<script>"x" & \'y\'</script>')).toBe(
      "&lt;script&gt;&quot;x&quot; &amp; &#39;y&#39;&lt;/script&gt;",
    );
  });

  it("escapes a value that looks like markup", () => {
    expect(escapeHtml("<img src=x onerror=alert(1)>")).not.toContain("<img");
  });
});

describe("html", () => {
  it("escapes interpolated values by default", () => {
    const out = html`<div>${"<b>bold</b>"}</div>`;
    expect(out).toBe("<div>&lt;b&gt;bold&lt;/b&gt;</div>");
  });

  it("keeps static markup untouched", () => {
    expect(html`<div class="x"></div>`).toBe('<div class="x"></div>');
  });

  it("escapes values that are not strings", () => {
    expect(html`<i>${42}</i>`).toBe("<i>42</i>");
  });
});
