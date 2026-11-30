import { ADMIN_LIVE_TRANSPORT } from './app/core/live/admin-live-transport';

// Component tests supply HTTP responses explicitly. Transport behavior is exercised by the two-app browser journeys.
export default [{ provide: ADMIN_LIVE_TRANSPORT, useValue: () => () => undefined }];
