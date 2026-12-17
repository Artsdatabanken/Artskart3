// jsdom does not implement ResizeObserver, which OpenLayers' Map constructor requires.
class ResizeObserverStub {
  observe(): void {} // eslint-disable-line @typescript-eslint/no-empty-function
  unobserve(): void {} // eslint-disable-line @typescript-eslint/no-empty-function
  disconnect(): void {} // eslint-disable-line @typescript-eslint/no-empty-function
}

globalThis.ResizeObserver = ResizeObserverStub as unknown as typeof ResizeObserver;

// jsdom has no canvas and returns null anyway, but prints a "Not implemented" message first.
// Specs that run with @vitest-environment node have no HTMLCanvasElement.
if (typeof HTMLCanvasElement !== 'undefined') HTMLCanvasElement.prototype.getContext = () => null;

// Lit skips warnings whose code is already in this set; the design system's components load Lit's dev build in tests.
(globalThis as { litIssuedWarnings?: Set<string> }).litIssuedWarnings = new Set(['dev-mode']);

// Fails the test that sends a real request; components catch the rejection, so it would otherwise pass silently.
// onTestFinished, not afterEach: a throwing afterEach skips TestBed's reset and fails every following test.
const unmockedRequests: string[] = [];
globalThis.fetch = (input) => {
  unmockedRequests.push(input instanceof Request ? input.url : String(input));
  return Promise.reject(new TypeError('Unmocked request'));
};
beforeEach(() => {
  onTestFinished(() => {
    if (unmockedRequests.length) {
      throw new Error(`Unmocked HTTP request(s): ${unmockedRequests.splice(0).join(', ')}`);
    }
  });
});

// jsdom keeps focus on an element inside a removed shadow host, which leaves document.activeElement null for every
// later test. Focusing and removing a light-DOM element clears it.
beforeEach(() => {
  if (typeof document === 'undefined' || document.activeElement !== null || !document.body) return;
  const focusReset = document.createElement('input');
  document.body.append(focusReset);
  focusReset.focus();
  focusReset.remove();
});

// Newer Node versions ship a global localStorage that shadows jsdom's and is undefined without --localstorage-file
// Required if running Node version 26
if (typeof globalThis.localStorage === 'undefined') {
  const items = new Map<string, string>();
  const memoryStorage: Storage = {
    get length() {
      return items.size;
    },
    clear: () => items.clear(),
    getItem: key => items.get(key) ?? null,
    key: index => Array.from(items.keys())[index] ?? null,
    removeItem: key => void items.delete(key),
    setItem: (key, value) => void items.set(key, String(value)),
  };
  Object.defineProperty(globalThis, 'localStorage', { configurable: true, value: memoryStorage });
}

// jsdom has no native dialog top layer. Real focus containment is exercised in browser checks.
// Specs that run with @vitest-environment node have no HTMLDialogElement.
if (typeof HTMLDialogElement !== 'undefined') {
  for (const method of ['show', 'showModal'] as const) {
    if (!HTMLDialogElement.prototype[method]) {
      Object.defineProperty(HTMLDialogElement.prototype, method, {
        configurable: true,
        value(this: HTMLDialogElement) {
          this.setAttribute('open', '');
        },
      });
    }
  }
  if (!HTMLDialogElement.prototype.close) {
    Object.defineProperty(HTMLDialogElement.prototype, 'close', {
      configurable: true,
      value(this: HTMLDialogElement) {
        this.removeAttribute('open');
      },
    });
  }
}
