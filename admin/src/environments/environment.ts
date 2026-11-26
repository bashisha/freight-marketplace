/** Development: the API from `dotnet run` (Development, Dev:Fakes) on port 5219. */
export const environment = {
  production: false,
  apiBaseUrl: 'http://localhost:5219',
  requestTimeoutMs: 20000,
  idleMinutes: 30,
  pollMs: 30000,
  mapTileUrl: 'https://tile.openstreetmap.org/{z}/{x}/{y}.png',
  mapAttribution: '&copy; OpenStreetMap contributors',
};
