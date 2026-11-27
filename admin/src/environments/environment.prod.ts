/** Production. API at api.find-load.com.et. TODO(owner): a map tile provider whose terms allow this use, if traffic grows. */
export const environment = {
  production: true,
  apiBaseUrl: 'https://api.find-load.com.et',
  requestTimeoutMs: 20000,
  idleMinutes: 30,
  pollMs: 30000,
  mapTileUrl: 'https://tile.openstreetmap.org/{z}/{x}/{y}.png',
  mapAttribution: '&copy; OpenStreetMap contributors',
};
