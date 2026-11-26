import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { of } from 'rxjs';

import { ApiMock, ok } from '../../../testing/api-mock';
import { testI18n } from '../../../testing/test-i18n';
import { CarrierView, DocumentItem, PayoutAccountItem } from '../../core/api/api.types';
import { ApiService } from '../../core/api/api.service';
import { SessionService } from '../../core/auth/session.service';
import { buildChecklist } from './checklist';
import { DocumentsPage } from './documents.page';
import { DriversPage } from './drivers.page';
import { PayoutAccountPage } from './payout-account.page';
import { SetupPage } from './setup.page';

const me = 'u1';
const carrier = (overrides: Partial<CarrierView> = {}, owner = true): CarrierView => ({
  id: 'c1', name: 'Haile Transport', isCompany: false,
  members: [{ userId: me, phone: '+251911000001', displayName: 'Haile', isOwner: owner, isDriver: true, canBid: owner },
            { userId: 'd2', phone: '+251911000002', displayName: 'Driver Two', isOwner: false, isDriver: true, canBid: false }],
  trucks: [{ id: 't1', plateNumber: '3-AB123', truckTypeCode: 'flatbed', capacityTonnes: 8 }],
  ...overrides,
});
const doc = (type: DocumentItem['type'], status: DocumentItem['status'], extra: Partial<DocumentItem> = {}): DocumentItem =>
  ({ id: `${type}-${status}`, type, status, rejectReason: null, expiresOn: null, truckId: null, ...extra });

async function setup(api: ApiMock) {
  localStorage.clear();
  TestBed.configureTestingModule({ providers: [provideRouter([]), testI18n(), { provide: ApiService, useValue: api }] });
  await TestBed.inject(SessionService).setTokens({ accessToken: 'a', refreshToken: 'r', userId: me, isNewUser: false });
  const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
  return { navigate };
}

describe('verification checklist', () => {
  const today = new Date('2026-12-01');

  it('checklist_reflectsDocumentStatuses', () => {
    const items = buildChecklist({
      userId: me, carrier: carrier(), today,
      docs: [
        doc('NationalId', 'Approved'),
        doc('DriverLicense', 'Rejected', { rejectReason: 'Photo is blurry' }),
        doc('TruckRegistration', 'Pending', { truckId: 't1' }),
      ],
      payoutAccounts: [],
    });
    const state = Object.fromEntries(items.map((i) => [i.key, i.state]));
    expect(state).toEqual({
      nationalId: 'approved', driverLicense: 'rejected', 'truckRegistration:t1': 'pending', 'truckInsurance:t1': 'missing', payoutAccount: 'missing',
    });
    expect(items.find((i) => i.key === 'driverLicense')!.reason).toBe('Photo is blurry');
  });

  it('expiredLicence_countsAsMissing_andNewestWins', () => {
    const items = buildChecklist({
      userId: me, carrier: carrier(), today, payoutAccounts: [],
      docs: [doc('DriverLicense', 'Pending'), doc('DriverLicense', 'Approved', { expiresOn: '2026-11-30' })],
    });
    expect(items.find((i) => i.key === 'driverLicense')!.state).toBe('pending');
  });

  it('companyNeedsBusinessLicence_ownerNeedsTruckAndPayout_driverOnlyOwnDocs', () => {
    const company = buildChecklist({ userId: me, carrier: carrier({ isCompany: true, trucks: [] }), today, docs: [], payoutAccounts: [] });
    expect(company.map((i) => i.key)).toEqual(['nationalId', 'driverLicense', 'businessLicense', 'truck', 'payoutAccount']);
    const driver = buildChecklist({ userId: me, carrier: carrier({}, false), today, docs: [], payoutAccounts: [] });
    expect(driver.map((i) => i.key)).toEqual(['nationalId', 'driverLicense']);
  });

  it('approvedPayoutAccount_isApproved', () => {
    const accounts = [{ status: 'Approved' } as PayoutAccountItem];
    const items = buildChecklist({ userId: me, carrier: carrier(), today, docs: [], payoutAccounts: accounts });
    expect(items.find((i) => i.key === 'payoutAccount')!.state).toBe('approved');
  });
});

describe('SetupPage', () => {
  it('setup_createsCarrierAndShowsChecklist', async () => {
    const createCarrier = ok({ id: 'c1' });
    await setup({
      createCarrier, myCarrier: vi.fn().mockReturnValue(of(carrier())), myLoads: ok([]), myInvitations: ok([]),
      myDocuments: ok([]), payoutAccounts: ok([]),
    });
    const fixture = TestBed.createComponent(SetupPage);
    const page = fixture.componentInstance;
    page.name.set('Haile Transport');
    page.ownerAlsoDrives.set(true);
    await page.create();
    expect(createCarrier).toHaveBeenCalledWith({ name: 'Haile Transport', isCompany: false, ownerAlsoDrives: true });
    fixture.detectChanges();
    expect(page.items().map((i) => i.key)).toContain('nationalId');
    expect(fixture.nativeElement.textContent).toContain('Your ID');
  });
});

describe('DocumentsPage', () => {
  it('documents_licenceRequiresExpiry', async () => {
    const uploadDocument = ok({ id: 'D1' });
    await setup({ uploadDocument, myDocuments: ok([]), myCarrier: ok(carrier()) });
    const page = TestBed.createComponent(DocumentsPage).componentInstance;
    page.type.set('DriverLicense');
    page.file.set(new Blob(['x'], { type: 'image/jpeg' }));
    await page.upload();
    expect(uploadDocument).not.toHaveBeenCalled();
    expect(page.error()).toBeTruthy();

    page.expiresOn.set('2028-05-01');
    await page.upload();
    const form = uploadDocument.mock.calls[0][0] as FormData;
    expect(form.get('type')).toBe('DriverLicense');
    expect(form.get('expiresOn')).toBe('2028-05-01');
    expect(form.get('file')).toBeInstanceOf(Blob);
  });

  it('truckDocument_requiresTruck_andSendsIt', async () => {
    const uploadDocument = ok({ id: 'D1' });
    await setup({ uploadDocument, myDocuments: ok([]), myCarrier: ok(carrier()) });
    const page = TestBed.createComponent(DocumentsPage).componentInstance;
    page.type.set('TruckRegistration');
    page.file.set(new Blob(['x'], { type: 'image/jpeg' }));
    await page.upload();
    expect(uploadDocument).not.toHaveBeenCalled();
    page.truckId.set('t1');
    await page.upload();
    expect((uploadDocument.mock.calls[0][0] as FormData).get('truckId')).toBe('t1');
  });
});

describe('PayoutAccountPage', () => {
  it('payoutAccount_requiresOtpThenSubmits', async () => {
    const requestPayoutOtp = ok(undefined);
    const submitPayoutAccount = ok({ id: 'P1' });
    await setup({ requestPayoutOtp, submitPayoutAccount, payoutAccounts: ok([]), payoutBanks: ok([]) });
    TestBed.inject(SessionService).user.set({ userId: me, phone: '+251911000001', displayName: 'Haile' });
    const page = TestBed.createComponent(PayoutAccountPage).componentInstance;
    await page.ngOnInit();
    expect(page.accountNumber()).toBe('+251911000001'); // telebirr prefilled with own phone
    page.accountName.set('Haile G');
    await page.submit();
    expect(submitPayoutAccount).not.toHaveBeenCalled(); // no code yet
    await page.sendCode();
    expect(requestPayoutOtp).toHaveBeenCalled();
    page.otpCode.set('123456');
    await page.submit();
    expect(submitPayoutAccount).toHaveBeenCalledWith({ kind: 'Telebirr', bankCode: null, accountNumber: '+251911000001', accountName: 'Haile G', otpCode: '123456' });
  });

  it('payoutAccount_bankRequiresBank', async () => {
    const submitPayoutAccount = ok({ id: 'P1' });
    await setup({ submitPayoutAccount, payoutAccounts: ok([]), payoutBanks: ok([{ code: '656', name: 'CBE' }]), requestPayoutOtp: ok(undefined) });
    const page = TestBed.createComponent(PayoutAccountPage).componentInstance;
    await page.ngOnInit();
    page.kind.set('Bank');
    page.accountNumber.set('1000123456789');
    page.accountName.set('Haile G');
    page.otpCode.set('123456');
    await page.submit();
    expect(submitPayoutAccount).not.toHaveBeenCalled();
    page.bankCode.set('656');
    await page.submit();
    expect(submitPayoutAccount).toHaveBeenCalledWith(expect.objectContaining({ kind: 'Bank', bankCode: '656' }));
  });
});

describe('DriversPage', () => {
  it('drivers_ownerTogglesCanBid_andInvites', async () => {
    const setCanBid = ok(undefined);
    const inviteDriver = ok({ id: 'i1' });
    await setup({ myCarrier: ok(carrier()), setCanBid, inviteDriver });
    const page = TestBed.createComponent(DriversPage).componentInstance;
    await page.refresh();
    expect(page.isOwner()).toBe(true);
    await page.toggleCanBid('d2', true);
    expect(setCanBid).toHaveBeenCalledWith('d2', true);
    page.invitePhone.set('0911 22 33 44');
    page.inviteCanBid.set(true);
    await page.invite();
    expect(inviteDriver).toHaveBeenCalledWith('+251911223344', true);
  });

  it('drivers_nonOwnerSeesReadOnly', async () => {
    await setup({ myCarrier: ok(carrier({}, false)) });
    const fixture = TestBed.createComponent(DriversPage);
    await fixture.componentInstance.refresh();
    fixture.detectChanges();
    expect(fixture.componentInstance.isOwner()).toBe(false);
    expect(fixture.nativeElement.querySelector('ion-toggle')).toBeNull();
    expect(fixture.nativeElement.textContent).toContain('Driver Two');
  });
});
