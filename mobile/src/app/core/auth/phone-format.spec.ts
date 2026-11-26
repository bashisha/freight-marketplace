import { formatPhoneHint } from './phone-format';

describe('formatPhoneHint', () => {
  it.each([
    ['0911 23 45 67', '+251911234567'],
    ['911234567', '+251911234567'],
    ['251911234567', '+251911234567'],
    ['+251-911-234-567', '+251911234567'],
    ['00251911234567', '+251911234567'],
    ['0712345678', '+251712345678'],
  ])('phoneHint_acceptsLocalFormats %s', (input, expected) => {
    expect(formatPhoneHint(input)).toBe(expected);
  });

  it.each(['0111234567', '12345', '+254711234567', '', '09112345678'])('phoneHint_rejects %s', (input) => {
    expect(formatPhoneHint(input)).toBeNull();
  });
});
