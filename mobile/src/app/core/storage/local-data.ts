import { Preferences } from '@capacitor/preferences';

/**
 * Prefixes of per-user data kept on the phone. Cleared on sign-out so the next person on a shared phone
 * sees nothing of the last one. (The delivery outbox is handled separately: it holds proof not yet sent.)
 */
export const USER_DATA_PREFIXES = ['context.', 'cache.', 'payment.'];

export async function clearUserData(): Promise<void> {
  const { keys } = await Preferences.keys();
  await Promise.all(keys.filter((k) => USER_DATA_PREFIXES.some((p) => k.startsWith(p))).map((key) => Preferences.remove({ key })));
}
