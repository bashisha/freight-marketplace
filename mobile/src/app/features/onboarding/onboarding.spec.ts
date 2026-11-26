import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { Preferences } from '@capacitor/preferences';
import { of } from 'rxjs';

import { ApiMock, fail, ok } from '../../../testing/api-mock';
import { testI18n } from '../../../testing/test-i18n';
import { CarrierView, LoadView } from '../../core/api/api.types';
import { ApiService } from '../../core/api/api.service';
import { SessionService } from '../../core/auth/session.service';
import { RoleService } from '../../core/context/role.service';
import { ProfilePage } from './profile.page';
import { WelcomePage } from './welcome.page';

const me = 'u1';
const carrier = (owner = true): CarrierView => ({
  id: 'c1', name: 'Haile Transport', isCompany: false, trucks: [],
  members: [{ userId: me, phone: '+251911000001', displayName: 'Haile', isOwner: owner, isDriver: true, canBid: owner }],
});
const aLoad = { id: 'L1', status: 'Open' } as LoadView;

async function setup(api: ApiMock) {
  localStorage.clear();
  TestBed.configureTestingModule({ providers: [provideRouter([]), testI18n(), { provide: ApiService, useValue: api }] });
  await TestBed.inject(SessionService).setTokens({ accessToken: 'a', refreshToken: 'r', userId: me, isNewUser: false });
  const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
  return { roles: TestBed.inject(RoleService), navigate };
}

const newUser = (): ApiMock => ({ myCarrier: fail(404, 'not_found'), myLoads: ok([]), myInvitations: ok([]) });

describe('RoleService', () => {
  it('start_carrierOnly_goesToCarrierArea', async () => {
    const { roles } = await setup({ ...newUser(), myCarrier: ok(carrier()) });
    await roles.refresh();
    expect(roles.isCarrier()).toBe(true);
    expect(roles.isOwner()).toBe(true);
    expect(roles.canBid()).toBe(true);
    expect(roles.isShipper()).toBe(false);
    expect(roles.startRoute()).toEqual(['/c']);
  });

  it('start_shipperOnly_goesToShipperArea', async () => {
    const { roles } = await setup({ ...newUser(), myLoads: ok([aLoad]) });
    await roles.refresh();
    expect(roles.startRoute()).toEqual(['/s']);
  });

  it('start_newUser_showsRoleChoice', async () => {
    const { roles } = await setup(newUser());
    await roles.refresh();
    expect(roles.startRoute()).toBeNull();
  });

  it('start_withInvitation_staysOnWelcome', async () => {
    const { roles } = await setup({ ...newUser(), myLoads: ok([aLoad]), myInvitations: ok([{ id: 'i1', carrierName: 'Haile Transport', canBid: false }]) });
    await roles.refresh();
    expect(roles.startRoute()).toBeNull();
    expect(roles.pendingInvitations().length).toBe(1);
  });

  it('savedArea_winsWhenUserHasBoth', async () => {
    const { roles } = await setup({ ...newUser(), myCarrier: ok(carrier()), myLoads: ok([aLoad]) });
    await roles.setArea('shipper');
    await roles.refresh();
    expect(roles.startRoute()).toEqual(['/s']);
  });

  it('driverWithoutBidRight_cannotBid', async () => {
    const { roles } = await setup({ ...newUser(), myCarrier: ok(carrier(false)) });
    await roles.refresh();
    expect(roles.isOwner()).toBe(false);
    expect(roles.isDriver()).toBe(true);
    expect(roles.canBid()).toBe(false);
  });
});

describe('WelcomePage', () => {
  it('start_withInvitation_showsAccept', async () => {
    await setup({ ...newUser(), myInvitations: ok([{ id: 'i1', carrierName: 'Haile Transport', canBid: true }]) });
    const fixture = TestBed.createComponent(WelcomePage);
    fixture.detectChanges(); // first render starts ngOnInit
    await fixture.componentInstance.ngOnInit(); // wait for loading to finish
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Haile Transport');
    expect(fixture.nativeElement.textContent).toContain('Accept');
  });

  it('acceptInvitation_refreshesRolesAndEntersCarrier', async () => {
    const acceptInvitation = ok(undefined);
    const myCarrier = vi.fn().mockReturnValueOnce(fail(404, 'not_found')()).mockReturnValue(of(carrier(false)));
    const { navigate, roles } = await setup({
      ...newUser(), myCarrier, acceptInvitation,
      myInvitations: vi.fn().mockReturnValueOnce(of([{ id: 'i1', carrierName: 'Haile Transport', canBid: false }])).mockReturnValue(of([])),
    });
    const page = TestBed.createComponent(WelcomePage).componentInstance;
    await page.ngOnInit();
    await page.accept('i1');
    expect(acceptInvitation).toHaveBeenCalledWith('i1');
    expect(roles.isCarrier()).toBe(true);
    expect(roles.area()).toBe('carrier');
    expect(navigate).toHaveBeenCalledWith(['/c'], { replaceUrl: true });
  });

  it('choices_navigateToPostOrSetup', async () => {
    const { navigate, roles } = await setup(newUser());
    const page = TestBed.createComponent(WelcomePage).componentInstance;
    await page.ngOnInit();
    await page.choose('shipper');
    expect(navigate).toHaveBeenLastCalledWith(['/s/post'], { replaceUrl: true });
    expect(roles.area()).toBe('shipper');
    await page.choose('carrier');
    expect(navigate).toHaveBeenLastCalledWith(['/c/setup'], { replaceUrl: true });
  });

  it('knownUser_isSentToTheirArea', async () => {
    const { navigate } = await setup({ ...newUser(), myCarrier: ok(carrier()) });
    await TestBed.createComponent(WelcomePage).componentInstance.ngOnInit();
    expect(navigate).toHaveBeenCalledWith(['/c'], { replaceUrl: true });
  });
});

describe('ProfilePage', () => {
  it('profile_saveDisplayName', async () => {
    const updateMe = ok(undefined);
    await setup({ ...newUser(), updateMe, me: ok({ userId: me, phone: '+251911000001', displayName: 'Haile G.' }) });
    const page = TestBed.createComponent(ProfilePage).componentInstance;
    page.displayName.set('  Haile G.  ');
    await page.save();
    expect(updateMe).toHaveBeenCalledWith('Haile G.');
    expect(TestBed.inject(SessionService).user()?.displayName).toBe('Haile G.');
  });

  it('signOut_clearsEverything', async () => {
    const logout = ok(undefined);
    const { roles } = await setup({ ...newUser(), logout });
    await roles.setArea('carrier');
    await Preferences.set({ key: 'cache.nearby.last', value: '{}' });
    await TestBed.createComponent(ProfilePage).componentInstance.signOut();
    expect(logout).toHaveBeenCalledWith('r');
    expect(TestBed.inject(SessionService).isSignedIn()).toBe(false);
    expect((await Preferences.get({ key: 'context.area' })).value).toBeNull();
    expect((await Preferences.get({ key: 'cache.nearby.last' })).value).toBeNull();
  });

  it('signOut_offline_stillSignsOutLocally', async () => {
    await setup({ ...newUser(), logout: fail(0, 'offline') });
    await TestBed.createComponent(ProfilePage).componentInstance.signOut();
    expect(TestBed.inject(SessionService).isSignedIn()).toBe(false);
  });

  it('switchArea_goesToOtherArea', async () => {
    const { navigate, roles } = await setup({ ...newUser(), myCarrier: ok(carrier()) });
    await roles.refresh();
    await roles.setArea('carrier');
    await TestBed.createComponent(ProfilePage).componentInstance.switchArea();
    expect(roles.area()).toBe('shipper');
    expect(navigate).toHaveBeenCalledWith(['/s'], { replaceUrl: true });
  });
});
