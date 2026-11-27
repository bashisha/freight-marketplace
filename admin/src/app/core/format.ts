/** Staff screens show Gregorian dates in East Africa Time (UTC+3, no daylight saving), with the zone named. */
const dateFmt = new Intl.DateTimeFormat('en-GB', {
  timeZone: 'Africa/Addis_Ababa', day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', hour12: false,
});

/** `26 Nov 2026, 14:05 EAT`; a dash when there is no date. */
export function eat(iso: string | Date | null | undefined): string {
  if (!iso) return '—';
  const parts = Object.fromEntries(dateFmt.formatToParts(new Date(iso)).map((p) => [p.type, p.value]));
  return `${parts['day']} ${parts['month']} ${parts['year']}, ${parts['hour']}:${parts['minute']} EAT`;
}

const moneyFmt = new Intl.NumberFormat('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 });

/** `ETB 18,140.00`. */
export function etb(amount: number | null | undefined): string {
  return amount === null || amount === undefined ? '—' : `ETB ${moneyFmt.format(amount)}`;
}
