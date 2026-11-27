/** Production. TODO(owner): the real API address and a map tile provider whose terms allow this use. */
export const environment = {
  production: true,
  apiBaseUrl: 'https://api.example.et',
  requestTimeoutMs: 20000,
  idleMinutes: 30,
  pollMs: 30000,
  mapTileUrl: 'https://tile.openstreetmap.org/{z}/{x}/{y}.png',
  mapAttribution: '&copy; OpenStreetMap contributors',
};
