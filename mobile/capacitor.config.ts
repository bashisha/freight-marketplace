import type { CapacitorConfig } from '@capacitor/cli';

const config: CapacitorConfig = {
  // Placeholder ID until the owner picks the product name; changing it later means a new Play Store listing.
  appId: 'et.freight.app',
  appName: 'Freight',
  webDir: 'www',
  server: {
    // The app runs at https://localhost inside the WebView (secure context for GPS and camera).
    androidScheme: 'https',
  },
  plugins: {
    PushNotifications: { presentationOptions: ['badge', 'sound', 'alert'] },
  },
};

export default config;
