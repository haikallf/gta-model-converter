import { describe, expect, it, vi } from "vitest";
import { createStore } from "../src/state/store.js";

/** U1: the tiny store (11-ui-revamp-plan.md §8) must notify only on change. */

describe("createStore", () => {
  it("returns the initial state", () => {
    const store = createStore({ a: 1, b: "x" });
    expect(store.get()).toEqual({ a: 1, b: "x" });
  });

  it("merges a patch into the state", () => {
    const store = createStore({ a: 1, b: 2 });
    store.set({ b: 3 });
    expect(store.get()).toEqual({ a: 1, b: 3 });
  });

  it("notifies subscribers with the new state", () => {
    const store = createStore({ a: 1 });
    const fn = vi.fn();
    store.subscribe(fn);
    store.set({ a: 2 });
    expect(fn).toHaveBeenCalledTimes(1);
    expect(fn).toHaveBeenCalledWith({ a: 2 });
  });

  it("does not notify when the patch changes nothing", () => {
    const store = createStore({ a: 1 });
    const fn = vi.fn();
    store.subscribe(fn);
    store.set({ a: 1 });
    expect(fn).not.toHaveBeenCalled();
  });

  it("stops notifying after unsubscribe", () => {
    const store = createStore({ a: 1 });
    const fn = vi.fn();
    const off = store.subscribe(fn);
    off();
    store.set({ a: 2 });
    expect(fn).not.toHaveBeenCalled();
  });

  it("does not mutate the previous state object", () => {
    const store = createStore({ a: 1 });
    const before = store.get();
    store.set({ a: 2 });
    expect(before).toEqual({ a: 1 });
  });
});
