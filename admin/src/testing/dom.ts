import { RouterTestingHarness } from '@angular/router/testing';

/** Small DOM helpers for page tests. */
export function type(root: ParentNode, name: string, value: string): void {
  const input = root.querySelector<HTMLInputElement | HTMLTextAreaElement>(`[name="${name}"]`)!;
  input.value = value;
  input.dispatchEvent(new Event('input'));
}

export function choose(root: ParentNode, name: string, value: string): void {
  const select = root.querySelector<HTMLSelectElement>(`select[name="${name}"]`)!;
  select.value = value;
  select.dispatchEvent(new Event('change'));
}

export function button(root: ParentNode, text: string): HTMLButtonElement | undefined {
  return [...root.querySelectorAll<HTMLButtonElement>('button')].find((b) => b.textContent!.trim() === text);
}

export function click(root: ParentNode, text: string): void {
  const b = button(root, text);
  if (!b) throw new Error(`No button "${text}" in: ${(root as Element).textContent ?? ''}`);
  b.click();
}

export function key(k: string): void {
  document.dispatchEvent(new KeyboardEvent('keydown', { key: k, bubbles: true }));
}

/** Lets promises, HTTP callbacks and change detection run a few rounds. */
export async function settle(h: RouterTestingHarness, rounds = 5): Promise<void> {
  for (let i = 0; i < rounds; i++) {
    await new Promise((r) => setTimeout(r));
    h.detectChanges();
  }
}

/** The CDK overlay (dialogs) lives outside the routed component. */
export function overlay(): HTMLElement {
  return document.querySelector('.cdk-overlay-container') as HTMLElement;
}
