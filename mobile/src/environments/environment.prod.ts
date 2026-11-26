export const environment = {
  production: true,
  // TODO(owner): the production API address.
  apiBaseUrl: 'https://api.example.invalid',
  // TODO(owner): a production map tile provider (e.g. MapTiler or Stadia Maps) with its key and attribution.
  mapTileUrl: 'https://tile.openstreetmap.org/{z}/{x}/{y}.png',
  mapAttribution: '&copy; OpenStreetMap contributors',
  requestTimeoutMs: 20000,
  /** Photo/document uploads on 2G/EDGE need far longer than ordinary requests. */
  uploadTimeoutMs: 180000,
  defaultCenter: { lat: 13.4967, lng: 39.4753 },
};
