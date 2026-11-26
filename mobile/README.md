# Freight mobile app (Ionic + Angular + Capacitor)

One Android app for shippers, carrier owners and drivers. Design: `../docs/superpowers/specs/2026-11-25-freight-marketplace-design.md`;
build plan: `../docs/superpowers/plans/2026-11-26-phase1-mobile.md`.

## Run in a browser (development)

Needs Node 22+ and the API running with its development fakes (see `../README.md`).

```powershell
cd ..\api; dotnet run --project src/Freight.Api
```

```powershell
cd mobile; npm install; npx ng serve --port 8100
```

Open http://localhost:8100. Sign-in codes are readable at `http://localhost:5219/dev/last-sms?phone=+2519…`, and the
Chapa checkout is a local "Pay" page — no real SMS or money.

## Test

```powershell
npm run test:unit
```

```powershell
npm run test:android
```

```powershell
npm run test:e2e
```

`test:e2e` starts the API (fresh database, dev fakes) and the app, then drives a shipper and a carrier through a whole
job in Chrome. See `playwright.config.ts`.

## Build the Android app

Needs **Android Studio** (it brings the Android SDK and Java). It isn't installed on the development machine, so the
APK has not been built there yet.

1. Put the production API address and a map tile provider in `src/environments/environment.prod.ts`.
2. Put Firebase's `google-services.json` in `android/app/` (never commit it) for push notifications.
3. Build and copy the web app into the Android project:

   ```powershell
   npm run build; npx cap sync android
   ```

4. Debug APK:

   ```powershell
   cd android; .\gradlew.bat assembleDebug
   ```

   The file is `android/app/build/outputs/apk/debug/app-debug.apk`. For the Play Store, build a signed release
   bundle from Android Studio (Build → Generate Signed App Bundle).

Replace the placeholder icon and splash screen with `npx @capacitor/assets generate --android` after adding
`resources/icon.png` and `resources/splash.png`.

## Text and language

All screen text is in `src/assets/i18n/en.json`. Tigrinya goes in `src/assets/i18n/ti.json` using the same keys;
anything missing in Tigrinya shows in English. Dates use the Gregorian calendar.
