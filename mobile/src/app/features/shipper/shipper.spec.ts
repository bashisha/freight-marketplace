import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';

import { ApiMock, fail, ok } from '../../../testing/api-mock';
import { testI18n } from '../../../testing/test-i18n';
import { LoadView } from '../../core/api/api.types';
import { ApiService } from '../../core/api/api.service';
import { LocationService } from '../../core/device/location.service';
import { PhotoService } from '../../core/device/photo.service';
import { MapPickerComponent } from '../../shared/map-picker/map-picker.component';
import { LoadDetailPage } from './load-detail.page';
import { groupLoads, MyLoadsPage } from './my-loads.page';
import { emptyLoadForm, PostLoadForm, toPostLoadRequest, validateLoadForm } from './post-load.form';
import { PostLoadPage } from './post-load.page';

const now = new Date('2026-12-01T08:00:00Z');
const hours = (h: number) => new Date(now.getTime() + h * 3_600_000);

function filledForm(): PostLoadForm {
  return {
    ...emptyLoadForm(),
    pickup: { lat: 13.4967, lng: 39.4753 }, pickupLandmark: 'Behind Mekelle bus station',
    dropoff: { lat: 14.277, lng: 39.462 }, dropoffLandmark: 'Adigrat grain market',
    cargoTypeCode: 'grain', weightTonnes: 6, requiredTruckTypeCode: 'flatbed',
    windowStart: hours(48), windowEnd: hours(54), bidDeadline: hours(24), targetPrice: null, notes: 'Bags of teff',
  };
}

function setup(api: ApiMock) {
  localStorage.clear();
  TestBed.configureTestingModule({ providers: [provideRouter([]), testI18n(), { provide: ApiService, useValue: api }] });
  const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
  return { navigate };
}

describe('post-load form rules', () => {
  it('valid form has no errors', () => {
    expect(validateLoadForm(filledForm(), now)).toEqual({});
  });

  it('postLoad_deadlineAfterPickup_blocksSubmit', () => {
    expect(validateLoadForm({ ...filledForm(), bidDeadline: hours(49) }, now).bidDeadline).toBe('postLoad.errors.deadlineBeforePickup');
    expect(validateLoadForm({ ...filledForm(), bidDeadline: hours(-1) }, now).bidDeadline).toBe('postLoad.errors.deadlineInFuture');
  });

  it('windowEndMustFollowStart', () => {
    expect(validateLoadForm({ ...filledForm(), windowEnd: hours(47) }, now).windowEnd).toBe('postLoad.errors.windowEnd');
  });

  it('postLoad_otherCargo_requiresDescription', () => {
    expect(validateLoadForm({ ...filledForm(), cargoTypeCode: 'other', cargoOther: ' ' }, now).cargoOther).toBe('postLoad.errors.cargoOther');
    expect(validateLoadForm({ ...filledForm(), cargoTypeCode: 'other', cargoOther: 'Solar panels' }, now).cargoOther).toBeUndefined();
  });

  it('weightAndLandmarksAndPinsRequired', () => {
    const errors = validateLoadForm({ ...filledForm(), weightTonnes: 0, pickupLandmark: '', dropoff: null }, now);
    expect(Object.keys(errors).sort()).toEqual(['dropoff', 'pickupLandmark', 'weightTonnes']);
  });

  it('pinOutsideEthiopia_rejected', () => {
    expect(validateLoadForm({ ...filledForm(), pickup: { lat: -1.29, lng: 36.82 } }, now).pickup).toBe('errors.location_outside_ethiopia');
  });

  it('toRequest_sendsIsoTimesAndPublishFlag', () => {
    const req = toPostLoadRequest({ ...filledForm(), targetPrice: 18000 }, true);
    expect(req.pickupLat).toBe(13.4967);
    expect(req.pickupLng).toBe(39.4753);
    expect(req.bidDeadline).toBe(hours(24).toISOString());
    expect(req.targetPrice).toBe(18000);
    expect(req.publish).toBe(true);
  });
});

describe('MapPickerComponent', () => {
  it('mapPicker_emitsLatLngInRightOrder', () => {
    setup({});
    const picker = TestBed.createComponent(MapPickerComponent).componentInstance;
    const emitted: unknown[] = [];
    picker.picked.subscribe((p) => emitted.push(p));
    picker.onMapClick({ latlng: { lat: 13.78, lng: 39.6 } });
    expect(emitted).toEqual([{ lat: 13.78, lng: 39.6 }]);
  });
});

describe('PhotoService and LocationService', () => {
  it('photoService_asksCameraForCompressed1600pxJpeg', async () => {
    const getPhoto = vi.fn().mockResolvedValue({ dataUrl: 'data:image/jpeg;base64,AAAA', format: 'jpeg', saved: false });
    setup({});
    const photos = TestBed.inject(PhotoService);
    photos.camera = { getPhoto } as never;
    const blob = await photos.take('gallery');
    expect(getPhoto).toHaveBeenCalledWith(expect.objectContaining({ quality: 70, width: 1600, height: 1600 }));
    expect(blob.type).toBe('image/jpeg');
  });

  it('location_permissionDenied_returnsNull', async () => {
    setup({});
    const location = TestBed.inject(LocationService);
    location.geolocation = { getCurrentPosition: vi.fn().mockRejectedValue(new Error('User denied Geolocation')) } as never;
    expect(await location.current()).toBeNull();
  });

  it('location_success_returnsLatLng', async () => {
    setup({});
    const location = TestBed.inject(LocationService);
    location.geolocation = { getCurrentPosition: vi.fn().mockResolvedValue({ coords: { latitude: 13.5, longitude: 39.47 } }) } as never;
    expect(await location.current()).toEqual({ lat: 13.5, lng: 39.47 });
  });
});

describe('PostLoadPage', () => {
  it('postLoad_submitsThenUploadsPhotos', async () => {
    const postLoad = ok({ id: 'L1' });
    const addLoadPhoto = ok(undefined);
    const { navigate } = setup({ postLoad, addLoadPhoto, cargoTypes: ok([]), truckTypes: ok([]) });
    const page = TestBed.createComponent(PostLoadPage).componentInstance;
    page.form.set(filledForm());
    page.photos.set([new Blob(['a'], { type: 'image/jpeg' }), new Blob(['b'], { type: 'image/jpeg' })]);
    await page.submit(true, now);
    expect(postLoad).toHaveBeenCalledWith(expect.objectContaining({ pickupLandmark: 'Behind Mekelle bus station', publish: true }));
    expect(addLoadPhoto).toHaveBeenCalledTimes(2);
    expect(addLoadPhoto.mock.calls[0][0]).toBe('L1');
    expect(navigate).toHaveBeenCalledWith(['/s/load', 'L1'], { replaceUrl: true });
  });

  it('postLoad_invalid_doesNotCallApi', async () => {
    const postLoad = ok({ id: 'L1' });
    setup({ postLoad, cargoTypes: ok([]), truckTypes: ok([]) });
    const page = TestBed.createComponent(PostLoadPage).componentInstance;
    page.form.set({ ...filledForm(), bidDeadline: hours(60) });
    await page.submit(true, now);
    expect(postLoad).not.toHaveBeenCalled();
    expect(page.errors().bidDeadline).toBe('postLoad.errors.deadlineBeforePickup');
  });

  it('postLoad_apiValidationError_showsFieldMessage', async () => {
    setup({ postLoad: fail(422, 'location_outside_ethiopia', 'Pickup and drop-off must be in Ethiopia.'), cargoTypes: ok([]), truckTypes: ok([]) });
    const fixture = TestBed.createComponent(PostLoadPage);
    fixture.componentInstance.form.set(filledForm());
    await fixture.componentInstance.submit(true, now);
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Pickup and drop-off must be in Ethiopia.');
  });

  it('defaultDeadline_twoHoursBeforePickup', () => {
    setup({ cargoTypes: ok([]), truckTypes: ok([]) });
    const page = TestBed.createComponent(PostLoadPage).componentInstance;
    page.setWindowStart(hours(48));
    expect(page.form().bidDeadline).toEqual(hours(46));
  });
});

describe('My loads', () => {
  const load = (id: string, status: LoadView['status']) => ({ id, status }) as LoadView;

  it('myLoads_groupsByStatus', () => {
    const g = groupLoads([load('1', 'Open'), load('2', 'Draft'), load('3', 'InTransit'), load('4', 'Completed'), load('5', 'AwardedPaymentPending'), load('6', 'Cancelled')]);
    expect(g.open.map((l) => l.id)).toEqual(['1', '2']);
    expect(g.inProgress.map((l) => l.id)).toEqual(['3', '5']);
    expect(g.finished.map((l) => l.id)).toEqual(['4', '6']);
  });

  it('myLoads_showsBidCount', async () => {
    setup({ myLoads: ok([{ ...load('1', 'Open'), pickupLandmark: 'Mekelle', dropoffLandmark: 'Adigrat', bidCount: 3 }]) });
    const fixture = TestBed.createComponent(MyLoadsPage);
    fixture.detectChanges();
    await fixture.componentInstance.load();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('3 bids');
  });
});

describe('LoadDetailPage (shipper)', () => {
  const view = (status: LoadView['status']) => ({
    id: 'L1', status, pickupLandmark: 'Mekelle', dropoffLandmark: 'Adigrat', distanceKm: 87, pickupLat: 13.5, pickupLng: 39.47,
    dropoffLat: 14.27, dropoffLng: 39.46, weightTonnes: 6, cargoTypeCode: 'grain', requiredTruckTypeCode: 'flatbed',
    bidDeadline: hours(24).toISOString(), pickupWindowStart: hours(48).toISOString(), pickupWindowEnd: hours(54).toISOString(),
  }) as LoadView;

  it('loadDetail_cancelOnlyWhenOpenOrDraft', async () => {
    const cancelLoad = ok(undefined);
    setup({ load: ok(view('Open')), cancelLoad });
    const page = TestBed.createComponent(LoadDetailPage).componentInstance;
    page.id = 'L1';
    await page.refresh();
    expect(page.canCancel()).toBe(true);
    await page.cancel(true);
    expect(cancelLoad).toHaveBeenCalledWith('L1');

    page.load.set(view('AwardedPaid'));
    expect(page.canCancel()).toBe(false);
  });

  it('draft_canBePublished', async () => {
    const updateLoad = ok(undefined);
    setup({ load: ok(view('Draft')), updateLoad });
    const page = TestBed.createComponent(LoadDetailPage).componentInstance;
    page.id = 'L1';
    await page.refresh();
    await page.publish();
    expect(updateLoad).toHaveBeenCalledWith('L1', { publish: true });
  });
});
