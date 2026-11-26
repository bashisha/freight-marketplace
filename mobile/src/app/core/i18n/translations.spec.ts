// Static checks on the translation files. (The Ge'ez font is checked in the e2e tests, in a real browser.)
import en from '../../../assets/i18n/en.json';
import ti from '../../../assets/i18n/ti.json';

function keys(obj: Record<string, unknown>, prefix = ''): string[] {
  return Object.entries(obj).flatMap(([k, v]) =>
    v && typeof v === 'object' ? keys(v as Record<string, unknown>, `${prefix}${k}.`) : [`${prefix}${k}`],
  );
}

describe('translation files', () => {
  it('englishFile_hasCommonKeys', () => {
    expect(keys(en)).toEqual(expect.arrayContaining(['common.retry', 'common.offline', 'errors.generic']));
  });

  it('tigrinyaFile_onlyUsesKeysThatExistInEnglish', () => {
    const english = new Set(keys(en));
    expect(keys(ti as Record<string, unknown>).filter((k) => !english.has(k))).toEqual([]);
  });
});
