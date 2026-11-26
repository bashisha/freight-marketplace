import { DestroyRef } from '@angular/core';

import { environment } from '../../environments/environment';

/**
 * Runs `refresh` now and then every 30 seconds while the tab is visible, and again when the person comes back to the
 * tab. Stops when `destroyRef` is destroyed. `refresh` must only update list data, never state a dialog is bound to.
 */
export function poll(refresh: () => void, destroyRef: DestroyRef, ms = environment.pollMs): void {
  const visible = () => typeof document === 'undefined' || document.visibilityState === 'visible';
  const tick = () => {
    if (visible()) refresh();
  };
  const onVisible = () => tick();
  refresh();
  const timer = setInterval(tick, ms);
  document.addEventListener('visibilitychange', onVisible);
  destroyRef.onDestroy(() => {
    clearInterval(timer);
    document.removeEventListener('visibilitychange', onVisible);
  });
}
