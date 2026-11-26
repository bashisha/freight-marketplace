export const environment = {
  production: false,
  /** The API. `dotnet run --project api/src/Freight.Api` listens here in development. */
  apiBaseUrl: 'http://localhost:5219',
  /** OpenStreetMap's public tiles are for development only; production needs a tile provider (see environment.prod.ts). */
  mapTileUrl: 'https://tile.openstreetmap.org/{z}/{x}/{y}.png',
  mapAttribution: '&copy; OpenStreetMap contributors',
  requestTimeoutMs: 20000,
  /** Photo/document uploads on 2G/EDGE need far longer than ordinary requests. */
  uploadTimeoutMs: 180000,
  /** Mekelle, used when there's no location yet. */
  defaultCenter: { lat: 13.4967, lng: 39.4753 },
};
