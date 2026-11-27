import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';

import { ApiMock, ok } from '../../../testing/api-mock';
import { testI18n } from '../../../testing/test-i18n';
import { ApiService } from '../api/api.service';
import { SessionService } from '../auth/session.service';
import { RoleService } from '../context/role.service';
import { ProfilePage } from '../../features/onboarding/profile.page';
import { PushService } from './push.service';

type Listener = (payload: unknown) => void;

function fakePlugin() {
  const listeners = new Map<string, Listener>();
  return {
    listeners,
    requestPermissions: vi.fn().mockResolvedValue({ receive: 'granted' }),
    register: vi.fn().mockResolvedValue(undefined),
    addListener: vi.fn(async (event: string, cb: Listener) => { listeners.set(event, cb); return { remove: async () => undefined }; }),
    removeAllListeners: vi.fn().mockResolvedValue(undefined),
  };
}

function setup(api: ApiMock, native = true) {
  localStorage.clear();
  TestBed.configureTestingModule({ providers: [provideRouter([]), testI18n(), { provide: ApiService, useValue: api }] });
  const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
  const push = TestBed.inject(PushService);
  const plugin = fakePlugin();
  push.plugin = plugin as never;
  push.isNative = () => native;
  return { push, plugin, navigate };
}

describe('PushService', () => {
  it('notNative_doesNothing', async () => {
    const { push, plugin } = setup({}, false);
    await push.init();
    expect(plugin.requestPermissions).not.toHaveBeenCalled();
  });

  it('registers_andSendsTokenToApi', async () => {
    const registerDevice = ok(undefined);
    const { push, plugin } = setup({ registerDevice });
    await push.init();
    expect(plugin.register).toHaveBeenCalled();
    plugin.listeners.get('registration')!({ value: 'fcm-token-1' });
    expect(registerDevice).toHaveBeenCalledWith('fcm-token-1', 'android');
  });

  it('permissionDenied_doesNotRegister', async () => {
    const { push, plugin } = setup({});
    plugin.requestPermissions.mockResolvedValue({ receive: 'denied' });
    await push.init();
    expect(plugin.register).not.toHaveBeenCalled();
  });

  it('tapNewBid_routesToBids', async () => {
    const { push, plugin, navigate } = setup({ registerDevice: ok(undefined) });
    await push.init();
    plugin.listeners.get('pushNotificationActionPerformed')!({ notification: { data: { type: 'NewBid', loadId: 'L1' } } });
    expect(navigate).toHaveBeenCalledWith(['/s/load', 'L1', 'bids'], {});
  });

  it('bidWithdrawnPush_opensBids', () => {
    const { push } = setup({});
    expect(push.routeFor({ type: 'BidWithdrawn', loadId: 'L1' })).toEqual({ commands: ['/s/load', 'L1', 'bids'], extras: {} });
  });

  it('tapDocumentRejected_routesToDocuments', () => {
    const { push } = setup({});
    expect(push.routeFor({ type: 'DocumentRejected' })).toEqual({ commands: ['/c/documents'], extras: {} });
  });

  it('routing_dependsOnTypeAndArea', async () => {
    const { push } = setup({});
    expect(push.routeFor({ type: 'NewNearbyLoad', loadId: 'L1' })!.commands).toEqual(['/c/load', 'L1']);
    expect(push.routeFor({ type: 'BidAwarded', loadId: 'L1' })!.commands).toEqual(['/c/job', 'L1']);
    expect(push.routeFor({ type: 'Delivered', loadId: 'L1' })!.commands).toEqual(['/s/load', 'L1']);
    expect(push.routeFor({ type: 'LoadClosed', loadId: 'L1' })).toEqual({ commands: ['/c/bids'], extras: { queryParams: { segment: 'closed' } } });
    await TestBed.inject(RoleService).setArea('carrier');
    expect(push.routeFor({ type: 'DisputeResolved', loadId: 'L1' })!.commands).toEqual(['/c/job', 'L1']);
    await TestBed.inject(RoleService).setArea('shipper');
    expect(push.routeFor({ type: 'DisputeResolved', loadId: 'L1' })!.commands).toEqual(['/s/load', 'L1']);
    expect(push.routeFor({ type: 'Unknown' })).toBeNull();
  });

  it('signOut_unregisters', async () => {
    const unregisterDevice = ok(undefined);
    const { push, plugin } = setup({ registerDevice: ok(undefined), unregisterDevice, logout: ok(undefined) });
    await TestBed.inject(SessionService).setTokens({ accessToken: 'a', refreshToken: 'r', userId: 'u1', isNewUser: false });
    await push.init();
    plugin.listeners.get('registration')!({ value: 'fcm-token-1' });
    await TestBed.createComponent(ProfilePage).componentInstance.signOut();
    expect(unregisterDevice).toHaveBeenCalledWith('fcm-token-1');
  });
});
