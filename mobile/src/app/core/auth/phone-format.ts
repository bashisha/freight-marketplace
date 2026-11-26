/**
 * Client-side twin of the API's PhoneNumber.TryNormalize: Ethio telecom (9…) and Safaricom (7…) mobile numbers
 * with optional 0 / 251 / +251 / 00251 prefix and spaces or dashes. Used to enable the Continue button and to send
 * a clean number; the API remains the authority.
 */
export function formatPhoneHint(input: string | null | undefined): string | null {
  if (!input) return null;
  let s = input.replace(/[\s\-().]/g, '');
  if (s.startsWith('+251')) s = s.slice(4);
  else if (s.startsWith('00251')) s = s.slice(5);
  else if (s.startsWith('+')) return null;
  else if (s.startsWith('251') && s.length === 12) s = s.slice(3);
  else if (s.startsWith('0')) s = s.slice(1);
  return /^[97]\d{8}$/.test(s) ? `+251${s}` : null;
}
