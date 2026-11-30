/* Tiny reactive store with subscribe (11-ui-revamp-plan.md §8 "state/").
   No framework: `createStore` returns get/set/subscribe/use hooks. */

export interface Store<T> {
  get(): T;
  set(patch: Partial<T>): void;
  subscribe(fn: (state: T) => void): () => void;
}

export function createStore<T extends object>(initial: T): Store<T> {
  let state = initial;
  const listeners = new Set<(state: T) => void>();

  return {
    get: () => state,
    set(patch) {
      const next = { ...state, ...patch };
      if (Object.keys(next).every((k) => (next as Record<string, unknown>)[k] === (state as Record<string, unknown>)[k])) {
        return;
      }
      state = next;
      for (const fn of listeners) fn(state);
    },
    subscribe(fn) {
      listeners.add(fn);
      return () => listeners.delete(fn);
    },
  };
}
