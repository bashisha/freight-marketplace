import { Injectable } from '@angular/core';
import { Camera, CameraResultType, CameraSource } from '@capacitor/camera';

/** Longest side and JPEG quality for uploads: small enough for weak connections, clear enough to read a licence. */
export const PHOTO_MAX_PX = 1600;
export const PHOTO_QUALITY = 70;

@Injectable({ providedIn: 'root' })
export class PhotoService {
  /** The Capacitor plugin (a field so tests can replace it; plugin proxies can't be spied on). */
  camera: Pick<typeof Camera, 'getPhoto'> = Camera;

  /** Takes or picks a photo, resized by the camera plugin, as a JPEG blob ready to upload. */
  async take(source: 'camera' | 'gallery'): Promise<Blob> {
    const photo = await this.camera.getPhoto({
      quality: PHOTO_QUALITY,
      width: PHOTO_MAX_PX,
      height: PHOTO_MAX_PX,
      correctOrientation: true,
      resultType: CameraResultType.DataUrl,
      source: source === 'camera' ? CameraSource.Camera : CameraSource.Photos,
    });
    return dataUrlToBlob(photo.dataUrl!);
  }
}

export function dataUrlToBlob(dataUrl: string): Blob {
  const [header, base64] = dataUrl.split(',');
  const type = /data:([^;]+)/.exec(header)?.[1] ?? 'image/jpeg';
  const bytes = Uint8Array.from(atob(base64), (c) => c.charCodeAt(0));
  return new Blob([bytes], { type });
}
